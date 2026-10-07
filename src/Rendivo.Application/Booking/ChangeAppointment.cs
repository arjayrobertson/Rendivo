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
    ICustomerRepository customers,
    IAppointmentRepository appointments,
    AppointmentMover mover) : ICommandHandler<RescheduleAppointmentCommand, AppointmentResponse>
{
    public async Task<Result<AppointmentResponse>> Handle(RescheduleAppointmentCommand command, CancellationToken cancellationToken)
    {
        var tenant = await tenants.GetByIdAsync(tenantContext.RequiredTenantId(), cancellationToken);
        var appointment = await appointments.GetByIdAsync(command.AppointmentId, cancellationToken);
        var customer = appointment is null ? null : await customers.GetByIdAsync(appointment.CustomerId, cancellationToken);
        if (tenant is null || appointment is null || customer is null)
        {
            return AppointmentErrors.NotFound;
        }

        // An owner's move isn't a guest booking, so the guest limit doesn't apply.
        return await mover.MoveAsync(
            tenant, appointment, customer, command.StaffMemberId, command.StartUtc!.Value, command.Version, applyGuestLimit: false, cancellationToken);
    }
}

/// <summary>Moves appointments for owners, customers, and guests (BKG-011–BKG-013, GST-006).</summary>
internal sealed class AppointmentMover(
    IServiceRepository services,
    IStaffMemberRepository staff,
    IAppointmentRepository appointments,
    BookingSchedule schedule,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    /// <param name="staffMemberId">Another staff member who offers the service; the current one when null.</param>
    /// <param name="version">The version the caller saw; the move fails if the appointment changed since (STS-004).</param>
    /// <param name="applyGuestLimit">Whether the guest limit is checked for the new date (GST-006).</param>
    public async Task<Result<AppointmentResponse>> MoveAsync(
        Tenant tenant,
        Appointment appointment,
        Customer customer,
        Guid? staffMemberId,
        DateTime startUtc,
        string? version,
        bool applyGuestLimit,
        CancellationToken cancellationToken)
    {
        if (appointment.Status is not (AppointmentStatus.Pending or AppointmentStatus.Confirmed))
        {
            return AppointmentErrors.InvalidStatusTransition;
        }

        var staffMember = await staff.GetByIdAsync(staffMemberId ?? appointment.StaffMemberId, cancellationToken);
        var service = await services.GetByIdAsync(appointment.ServiceId, cancellationToken);
        if (staffMember is null)
        {
            return StaffErrors.NotFound;
        }

        if (service is null || !BookingTargets.Offers(staffMember, service))
        {
            return BookingErrors.ServiceNotOffered;
        }

        if (BookingValidation.TryDecode(version, out var rowVersion))
        {
            appointments.ExpectVersion(appointment, rowVersion);
        }

        try
        {
            return await unitOfWork.InTransactionAsync<AppointmentResponse>(
                async transactionToken =>
                {
                    // The guest's new day first (CON-003); then the staff days, old ones too: the move frees time there.
                    if (applyGuestLimit)
                    {
                        await schedule.LockGuestDayAsync(tenant, customer, startUtc, transactionToken);
                    }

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

                    if (applyGuestLimit
                        && await schedule.CheckGuestLimitAsync(tenant, customer.Id, startUtc, appointment.Id, nowUtc, transactionToken) is { } limited)
                    {
                        return Result<AppointmentResponse>.Failure(limited);
                    }

                    var moved = appointment.Reschedule(staffMember.Id, startUtc, nowUtc, tenant.BookingPolicy.CancellationDeadline);
                    if (moved.IsFailure)
                    {
                        return Result<AppointmentResponse>.Failure(moved.Error);
                    }

                    await unitOfWork.SaveChangesAsync(transactionToken);
                    return AppointmentResponse.From(appointment, customer);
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
