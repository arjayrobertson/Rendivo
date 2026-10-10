using System.Diagnostics;
using FluentValidation;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Telemetry;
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

/// <summary>
/// Reads what decides the slots through <see cref="IAvailabilityCache"/> (AVL-008), then works them out for the
/// current time.
/// </summary>
internal sealed class GetAvailabilityQueryHandler(
    ITenantContext tenantContext,
    ITenantRepository tenants,
    IServiceRepository services,
    IStaffMemberRepository staff,
    IScheduleExceptionRepository timeOff,
    IAppointmentRepository appointments,
    IAvailabilityCache cache,
    TimeProvider timeProvider) : IQueryHandler<GetAvailabilityQuery, AvailabilityResponse>
{
    private static readonly Dictionary<string, Error> Errors = new[]
    {
        TenantErrors.NotFound, ServiceErrors.NotFound, StaffErrors.NotFound, BookingErrors.ServiceNotOffered,
    }.ToDictionary(error => error.Code);

    public async Task<Result<AvailabilityResponse>> Handle(GetAvailabilityQuery query, CancellationToken cancellationToken)
    {
        var key = new AvailabilityKey(tenantContext.RequiredTenantId(), query.ServiceId!.Value, query.StaffMemberId!.Value, query.Date!.Value);
        var loaded = false;
        var snapshot = await cache.GetOrLoadAsync(
            key,
            token =>
            {
                loaded = true;
                return LoadAsync(key, token);
            },
            cancellationToken);
        Activity.Current?.SetTag(RendivoTelemetry.Attributes.CacheHit, !loaded);

        if (snapshot.ErrorCode is { } code)
        {
            return Errors[code];
        }

        var inputs = snapshot.Inputs!;
        var slots = inputs.FindSlots(key.Date, timeProvider.GetUtcNow().UtcDateTime);

        return new AvailabilityResponse(
            inputs.TimeZoneId,
            key.Date,
            key.ServiceId,
            key.StaffMemberId,
            [.. slots.Select(slot => new SlotResponse(slot.StartUtc, slot.EndUtc))]);
    }

    private async Task<AvailabilitySnapshot> LoadAsync(AvailabilityKey key, CancellationToken cancellationToken)
    {
        var tenant = await tenants.GetByIdAsync(key.TenantId, cancellationToken);
        var service = await services.GetByIdAsync(key.ServiceId, cancellationToken);
        var staffMember = await staff.GetByIdAsync(key.StaffMemberId, cancellationToken);
        if (tenant is null)
        {
            return AvailabilitySnapshot.Failed(TenantErrors.NotFound);
        }

        if (service is null)
        {
            return AvailabilitySnapshot.Failed(ServiceErrors.NotFound);
        }

        if (staffMember is null)
        {
            return AvailabilitySnapshot.Failed(StaffErrors.NotFound);
        }

        // Inactive services and staff aren't shown (SVC-002, SVC-007); staff offer only their services (SVC-006).
        if (!service.IsActive || !staffMember.IsActive || staffMember.Services.All(assignment => assignment.ServiceId != service.Id))
        {
            return AvailabilitySnapshot.Failed(BookingErrors.ServiceNotOffered);
        }

        var policy = tenant.BookingPolicy;
        var busy = await BusyAroundAsync(staffMember.Id, key.Date, TimeZoneInfo.FindSystemTimeZoneById(tenant.TimeZoneId), service, cancellationToken);
        return new AvailabilitySnapshot(null, new AvailabilityInputs(
            tenant.TimeZoneId,
            policy.LeadTime,
            policy.BookingWindow,
            policy.CancellationDeadline,
            policy.MaxGuestBookingsPerDay,
            policy.SlotInterval,
            service.Duration,
            service.Buffer,
            [.. staffMember.WorkingHours.Select(hours => hours.ToRange()).Select(range => new CachedWorkingHours(range.Day, range.Start, range.End))],
            busy));
    }

    // Time off and active appointments that could overlap a slot on the date: from the day's start to its end plus
    // the longest a slot can run past it (AVL-003). Appointments block until their buffer ends.
    private async Task<IReadOnlyList<CachedBusyPeriod>> BusyAroundAsync(
        Guid staffMemberId,
        DateOnly date,
        TimeZoneInfo timeZone,
        Service service,
        CancellationToken cancellationToken)
    {
        var dayStartUtc = LocalTime.BoundaryToUtc(date.ToDateTime(TimeOnly.MinValue), timeZone);
        var dayEndUtc = LocalTime.BoundaryToUtc(date.AddDays(1).ToDateTime(TimeOnly.MinValue), timeZone);
        var windowEndUtc = dayEndUtc + service.Duration + service.Buffer;
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var exceptions = await timeOff.ListOverlappingAsync(staffMemberId, dayStartUtc, windowEndUtc, cancellationToken);
        var booked = await appointments.ListActiveOverlappingAsync(staffMemberId, dayStartUtc, windowEndUtc, nowUtc, cancellationToken);

        return
        [
            .. exceptions.Select(exception => new CachedBusyPeriod(exception.StartUtc, exception.EndUtc, null)),
            .. booked.Select(appointment => new CachedBusyPeriod(
                appointment.StartUtc,
                appointment.BlockedUntilUtc,
                appointment.Status == AppointmentStatus.Pending ? appointment.PendingExpiresAtUtc : null)),
        ];
    }
}
