using FluentValidation;
using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Application.Catalog;
using Rendivo.Application.Staff;
using Rendivo.Application.Tenants;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Common;
using Rendivo.Domain.Customers;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Booking;

/// <summary>
/// Moves an appointment to a new start, and optionally to another staff member who offers the service (F-042,
/// BKG-011). Owners only in Phase 1 (Q-05).
/// </summary>
/// <param name="Version">The version of the appointment being changed; the change fails if it's out of date (STS-004).</param>
public sealed record RescheduleAppointmentCommand(Guid AppointmentId, DateTime? StartUtc, Guid? StaffMemberId, string? Version)
    : ICommand<AppointmentResponse>;

/// <summary>What an appointment's status changes to (STS-001).</summary>
public enum AppointmentChange
{
    /// <summary>Owners only in Phase 1 (F-043, Q-05).</summary>
    Cancel,

    /// <summary>The appointment's staff member or an owner, once it has started (F-032).</summary>
    Complete,

    /// <summary>The appointment's staff member or an owner, once it has started (F-032).</summary>
    NoShow,
}

/// <summary>Cancels an appointment, or marks it completed or a no-show (STS-001).</summary>
public sealed record ChangeAppointmentStatusCommand(Guid AppointmentId, AppointmentChange Change, string? Version)
    : ICommand<AppointmentResponse>;

internal sealed class RescheduleAppointmentCommandValidator : AbstractValidator<RescheduleAppointmentCommand>
{
    public RescheduleAppointmentCommandValidator()
    {
        RuleFor(command => command.StartUtc).ValidStartUtc();
        RuleFor(command => command.Version).ValidVersion();
    }
}

internal sealed class ChangeAppointmentStatusCommandValidator : AbstractValidator<ChangeAppointmentStatusCommand>
{
    public ChangeAppointmentStatusCommandValidator() => RuleFor(command => command.Version).ValidVersion();
}

internal sealed class RescheduleAppointmentCommandHandler(
    ITenantContext tenantContext,
    ITenantRepository tenants,
    IServiceRepository services,
    IStaffMemberRepository staff,
    ICustomerRepository customers,
    IAppointmentRepository appointments,
    BookingSchedule schedule,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<RescheduleAppointmentCommand, AppointmentResponse>
{
    public async Task<Result<AppointmentResponse>> Handle(RescheduleAppointmentCommand command, CancellationToken cancellationToken)
    {
        var tenant = await tenants.GetByIdAsync(tenantContext.RequiredTenantId(), cancellationToken);
        var appointment = await appointments.GetByIdAsync(command.AppointmentId, cancellationToken);
        if (tenant is null || appointment is null)
        {
            return AppointmentErrors.NotFound;
        }

        if (appointment.Status is not (AppointmentStatus.Pending or AppointmentStatus.Confirmed))
        {
            return AppointmentErrors.InvalidStatusTransition;
        }

        var staffMember = await staff.GetByIdAsync(command.StaffMemberId ?? appointment.StaffMemberId, cancellationToken);
        var service = await services.GetByIdAsync(appointment.ServiceId, cancellationToken);
        if (staffMember is null)
        {
            return StaffErrors.NotFound;
        }

        if (service is null || !BookAppointmentCommandHandler.Offers(staffMember, service))
        {
            return BookingErrors.ServiceNotOffered;
        }

        if (BookingValidation.TryDecode(command.Version, out var version))
        {
            appointments.ExpectVersion(appointment, version);
        }

        var startUtc = command.StartUtc!.Value;
        try
        {
            return await unitOfWork.InTransactionAsync<AppointmentResponse>(
                async transactionToken =>
                {
                    // The old days too: the move frees time there (CON-003 orders the locks).
                    await schedule.LockAsync(
                        BookingSchedule.DaysOf(tenant, appointment.StaffMemberId, appointment.StartUtc, appointment.BlockedUntilUtc)
                            .Concat(BookingSchedule.DaysOf(tenant, staffMember.Id, startUtc, startUtc + appointment.Duration + appointment.Buffer)),
                        transactionToken);

                    var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
                    var broken = await schedule.CheckAsync(
                        tenant, staffMember, appointment.Duration, appointment.Buffer, startUtc, appointment.Id, nowUtc, transactionToken);
                    if (broken is not null)
                    {
                        return Result<AppointmentResponse>.Failure(broken);
                    }

                    var moved = appointment.Reschedule(staffMember.Id, startUtc, nowUtc, tenant.BookingPolicy.CancellationDeadline);
                    if (moved.IsFailure)
                    {
                        return Result<AppointmentResponse>.Failure(moved.Error);
                    }

                    await unitOfWork.SaveChangesAsync(transactionToken);
                    return await AppointmentResults.WithCustomerAsync(appointment, customers, transactionToken);
                },
                cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            return AppointmentErrors.ConcurrencyConflict;
        }
    }
}

internal sealed class ChangeAppointmentStatusCommandHandler(
    ITenantContext tenantContext,
    ITenantRepository tenants,
    ICurrentUser currentUser,
    IStaffMemberRepository staff,
    ICustomerRepository customers,
    IAppointmentRepository appointments,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<ChangeAppointmentStatusCommand, AppointmentResponse>
{
    public async Task<Result<AppointmentResponse>> Handle(ChangeAppointmentStatusCommand command, CancellationToken cancellationToken)
    {
        var tenant = await tenants.GetByIdAsync(tenantContext.RequiredTenantId(), cancellationToken);
        var appointment = await appointments.GetByIdAsync(command.AppointmentId, cancellationToken);
        if (tenant is null || appointment is null || !await AppointmentAccess.CanSeeAsync(currentUser, staff, appointment, cancellationToken))
        {
            return AppointmentErrors.NotFound;
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var changed = command.Change switch
        {
            AppointmentChange.Cancel => appointment.Cancel(nowUtc, tenant.BookingPolicy.CancellationDeadline),
            AppointmentChange.Complete => appointment.Complete(nowUtc),
            _ => appointment.MarkNoShow(nowUtc),
        };
        if (changed.IsFailure)
        {
            return changed.Error;
        }

        if (BookingValidation.TryDecode(command.Version, out var version))
        {
            appointments.ExpectVersion(appointment, version);
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // Another change was saved since this copy was read (STS-004, CON-004).
            return AppointmentErrors.ConcurrencyConflict;
        }

        return await AppointmentResults.WithCustomerAsync(appointment, customers, cancellationToken);
    }
}

internal static class AppointmentAccess
{
    /// <summary>Owners see every appointment; staff see their own (F-024, F-031, AUTH-005).</summary>
    public static async Task<bool> CanSeeAsync(
        ICurrentUser user,
        IStaffMemberRepository staff,
        Appointment appointment,
        CancellationToken cancellationToken)
    {
        if (user.Role == TenantRole.Owner)
        {
            return true;
        }

        return user.Role == TenantRole.Staff
            && user.UserId is { } userId
            && await staff.GetByUserIdAsync(userId, cancellationToken) is { } own
            && own.Id == appointment.StaffMemberId;
    }
}

internal static class AppointmentResults
{
    public static async Task<Result<AppointmentResponse>> WithCustomerAsync(
        Appointment appointment,
        ICustomerRepository customers,
        CancellationToken cancellationToken)
    {
        var customer = (await customers.ListByIdsAsync([appointment.CustomerId], cancellationToken)).Single();
        return AppointmentResponse.From(appointment, customer);
    }

    public static async Task<IReadOnlyList<AppointmentResponse>> WithCustomersAsync(
        IReadOnlyList<Appointment> list,
        ICustomerRepository customers,
        CancellationToken cancellationToken)
    {
        var byId = (await customers.ListByIdsAsync([.. list.Select(appointment => appointment.CustomerId).Distinct()], cancellationToken))
            .ToDictionary(customer => customer.Id);
        return [.. list.Select(appointment => AppointmentResponse.From(appointment, byId[appointment.CustomerId]))];
    }
}
