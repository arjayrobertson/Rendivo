using FluentValidation;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Application.Booking;
using Rendivo.Application.Catalog;
using Rendivo.Application.Staff;
using Rendivo.Application.Tenants;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Catalog;
using Rendivo.Domain.Common;
using Rendivo.Domain.Scheduling;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Scheduling;

/// <summary>
/// The slots at which a service can be booked with one staff member on one local date of the current tenant
/// (F-040, AVL-001). A snapshot: booking checks again (AVL-007).
/// </summary>
public sealed record GetAvailabilityQuery(Guid? ServiceId, Guid? StaffMemberId, DateOnly? Date) : IQuery<AvailabilityResponse>;

/// <summary>Slots in UTC, with the tenant's time zone so clients can show local times (AVL-006).</summary>
public sealed record AvailabilityResponse(
    string TimeZoneId,
    DateOnly Date,
    Guid ServiceId,
    Guid StaffMemberId,
    IReadOnlyList<SlotResponse> Slots);

/// <param name="StartUtc">When the appointment would start.</param>
/// <param name="EndUtc">When the service would end, before any buffer.</param>
public sealed record SlotResponse(DateTime StartUtc, DateTime EndUtc);

internal sealed class GetAvailabilityQueryValidator : AbstractValidator<GetAvailabilityQuery>
{
    public GetAvailabilityQueryValidator()
    {
        RuleFor(query => query.ServiceId).NotNull().WithMessage("Choose a service.");
        RuleFor(query => query.StaffMemberId).NotNull().WithMessage("Choose a staff member.");
        RuleFor(query => query.Date).NotNull().WithMessage("Choose a date, such as 2026-10-19.");
    }
}

internal sealed class GetAvailabilityQueryHandler(
    ITenantContext tenantContext,
    ITenantRepository tenants,
    IServiceRepository services,
    IStaffMemberRepository staff,
    IScheduleExceptionRepository timeOff,
    IAppointmentRepository appointments,
    TimeProvider timeProvider) : IQueryHandler<GetAvailabilityQuery, AvailabilityResponse>
{
    public async Task<Result<AvailabilityResponse>> Handle(GetAvailabilityQuery query, CancellationToken cancellationToken)
    {
        var tenant = await tenants.GetByIdAsync(tenantContext.RequiredTenantId(), cancellationToken);
        var service = await services.GetByIdAsync(query.ServiceId!.Value, cancellationToken);
        var staffMember = await staff.GetByIdAsync(query.StaffMemberId!.Value, cancellationToken);
        if (tenant is null)
        {
            return TenantErrors.NotFound;
        }

        if (service is null)
        {
            return ServiceErrors.NotFound;
        }

        if (staffMember is null)
        {
            return StaffErrors.NotFound;
        }

        // Inactive services and staff aren't shown (SVC-002, SVC-007); staff offer only their services (SVC-006).
        if (!service.IsActive || !staffMember.IsActive || staffMember.Services.All(assignment => assignment.ServiceId != service.Id))
        {
            return BookingErrors.ServiceNotOffered;
        }

        var date = query.Date!.Value;
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(tenant.TimeZoneId);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var busy = await BusyAroundAsync(staffMember.Id, date, timeZone, service, nowUtc, cancellationToken);

        var slots = Availability.FindSlots(new SlotSearch(
            date,
            timeZone,
            [.. staffMember.WorkingHours.Select(hours => hours.ToRange())],
            service.Duration,
            service.Buffer,
            tenant.BookingPolicy,
            busy,
            nowUtc));

        return new AvailabilityResponse(
            tenant.TimeZoneId,
            date,
            service.Id,
            staffMember.Id,
            [.. slots.Select(slot => new SlotResponse(slot.StartUtc, slot.EndUtc))]);
    }

    // Time off and active appointments that could overlap a slot on the date: from the day's start to its end plus
    // the longest a slot can run past it (AVL-003). Appointments block until their buffer ends.
    private async Task<IReadOnlyCollection<BusyPeriod>> BusyAroundAsync(
        Guid staffMemberId,
        DateOnly date,
        TimeZoneInfo timeZone,
        Service service,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var dayStartUtc = LocalTime.BoundaryToUtc(date.ToDateTime(TimeOnly.MinValue), timeZone);
        var dayEndUtc = LocalTime.BoundaryToUtc(date.AddDays(1).ToDateTime(TimeOnly.MinValue), timeZone);
        var windowEndUtc = dayEndUtc + service.Duration + service.Buffer;
        var exceptions = await timeOff.ListOverlappingAsync(staffMemberId, dayStartUtc, windowEndUtc, cancellationToken);
        var booked = await appointments.ListActiveOverlappingAsync(staffMemberId, dayStartUtc, windowEndUtc, nowUtc, cancellationToken);

        return
        [
            .. exceptions.Select(exception => new BusyPeriod(exception.StartUtc, exception.EndUtc)),
            .. booked.Select(appointment => new BusyPeriod(appointment.StartUtc, appointment.BlockedUntilUtc)),
        ];
    }
}
