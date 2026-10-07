using FluentValidation;
using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Application.Auth;
using Rendivo.Application.Common;
using Rendivo.Application.Tenants;
using Rendivo.Application.Users;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Common;
using Rendivo.Domain.Customers;
using Rendivo.Domain.Users;

namespace Rendivo.Application.Booking;

// Customers and guests act on their own bookings at the business in the URL. A guest proves the booking is theirs
// with the secret from its manage link (GST-012); a signed-in customer with a verified email by their account
// (AUTH-013). Each command takes ManageToken for the first and null for the second.

/// <summary>One of the caller's own appointments.</summary>
public sealed record GetCustomerAppointmentQuery(Guid AppointmentId, string? ManageToken) : IQuery<AppointmentResponse>;

/// <summary>The signed-in customer's appointments at the business, in every status, earliest first.</summary>
public sealed record ListCustomerAppointmentsQuery : IQuery<IReadOnlyList<AppointmentResponse>>;

/// <summary>Cancels one of the caller's own appointments; inside the cancellation deadline it's flagged late (BKG-010).</summary>
public sealed record CancelCustomerAppointmentCommand(Guid AppointmentId, string? ManageToken, string? Version)
    : ICommand<AppointmentResponse>;

/// <summary>
/// Moves one of the caller's own appointments, optionally to another staff member who offers the service (F-042). A
/// guest's move must stay within the guest limit on the new date (GST-006).
/// </summary>
public sealed record RescheduleCustomerAppointmentCommand(
    Guid AppointmentId,
    string? ManageToken,
    DateTime? StartUtc,
    Guid? StaffMemberId,
    string? Version) : ICommand<AppointmentResponse>;

internal sealed class CancelCustomerAppointmentCommandValidator : AbstractValidator<CancelCustomerAppointmentCommand>
{
    public CancelCustomerAppointmentCommandValidator() => RuleFor(command => command.Version).ValidVersion();
}

internal sealed class RescheduleCustomerAppointmentCommandValidator : AbstractValidator<RescheduleCustomerAppointmentCommand>
{
    public RescheduleCustomerAppointmentCommandValidator()
    {
        RuleFor(command => command.StartUtc).ValidStartUtc();
        RuleFor(command => command.Version).ValidVersion();
    }
}

/// <summary>A signed-in customer and their account.</summary>
internal sealed record SignedInCustomer(Customer Customer, User Account);

/// <summary>Finds the signed-in customer, and the appointments a customer or guest may act on.</summary>
internal sealed class SelfServiceAccess(
    ICurrentUser currentUser,
    IUserRepository users,
    ICustomerRepository customers,
    IAppointmentRepository appointments)
{
    /// <summary>The signed-in customer at the current business (AUTH-012), with their account.</summary>
    /// <param name="requireVerifiedEmail">Whether the account's email must be verified (AUTH-013).</param>
    public async Task<Result<SignedInCustomer>> CurrentCustomerAsync(bool requireVerifiedEmail, CancellationToken cancellationToken)
    {
        var account = currentUser.UserId is { } userId ? await users.GetByIdAsync(userId, cancellationToken) : null;
        if (account is null)
        {
            return AuthErrors.Unauthenticated;
        }

        var customer = await customers.GetByUserIdAsync(account.Id, cancellationToken);
        if (customer is null)
        {
            return AuthErrors.Forbidden;
        }

        if (requireVerifiedEmail && !account.IsEmailVerified)
        {
            return CustomerErrors.EmailNotVerified;
        }

        return new SignedInCustomer(customer, account);
    }

    /// <summary>
    /// The appointment, if the caller may act on it: with its manage token (GST-012), or as the signed-in customer
    /// who holds it, once their email is verified (AUTH-013). Anything else is <c>Appointment.NotFound</c>, so a
    /// wrong token doesn't reveal that the appointment exists.
    /// </summary>
    public async Task<Result<(Appointment Appointment, Customer Customer)>> FindAppointmentAsync(
        Guid appointmentId,
        string? manageToken,
        CancellationToken cancellationToken)
    {
        if (manageToken is not null)
        {
            var linked = await appointments.GetByIdAsync(appointmentId, cancellationToken);
            if (linked?.ManageTokenHash is not { } hash || !SecretTokens.Matches(manageToken, hash))
            {
                return AppointmentErrors.NotFound;
            }

            return (linked, (await customers.GetByIdAsync(linked.CustomerId, cancellationToken))!);
        }

        var current = await CurrentCustomerAsync(requireVerifiedEmail: true, cancellationToken);
        if (current.IsFailure)
        {
            return current.Error;
        }

        var own = await appointments.GetByIdAsync(appointmentId, cancellationToken);
        if (own is null || own.CustomerId != current.Value.Customer.Id)
        {
            return AppointmentErrors.NotFound;
        }

        return (own, current.Value.Customer);
    }
}

internal sealed class GetCustomerAppointmentQueryHandler(SelfServiceAccess access)
    : IQueryHandler<GetCustomerAppointmentQuery, AppointmentResponse>
{
    public async Task<Result<AppointmentResponse>> Handle(GetCustomerAppointmentQuery query, CancellationToken cancellationToken)
    {
        var found = await access.FindAppointmentAsync(query.AppointmentId, query.ManageToken, cancellationToken);
        return found.IsFailure ? found.Error : AppointmentResponse.From(found.Value.Appointment, found.Value.Customer);
    }
}

internal sealed class ListCustomerAppointmentsQueryHandler(SelfServiceAccess access, IAppointmentRepository appointments)
    : IQueryHandler<ListCustomerAppointmentsQuery, IReadOnlyList<AppointmentResponse>>
{
    public async Task<Result<IReadOnlyList<AppointmentResponse>>> Handle(ListCustomerAppointmentsQuery query, CancellationToken cancellationToken)
    {
        var current = await access.CurrentCustomerAsync(requireVerifiedEmail: true, cancellationToken);
        if (current.IsFailure)
        {
            return current.Error;
        }

        var customer = current.Value.Customer;
        var list = await appointments.ListForCustomerAsync(customer.Id, cancellationToken);
        return Result<IReadOnlyList<AppointmentResponse>>.Success([.. list.Select(appointment => AppointmentResponse.From(appointment, customer))]);
    }
}

internal sealed class CancelCustomerAppointmentCommandHandler(
    ITenantContext tenantContext,
    ITenantRepository tenants,
    SelfServiceAccess access,
    IAppointmentRepository appointments,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<CancelCustomerAppointmentCommand, AppointmentResponse>
{
    public async Task<Result<AppointmentResponse>> Handle(CancelCustomerAppointmentCommand command, CancellationToken cancellationToken)
    {
        var found = await access.FindAppointmentAsync(command.AppointmentId, command.ManageToken, cancellationToken);
        var tenant = await tenants.GetByIdAsync(tenantContext.RequiredTenantId(), cancellationToken);
        if (found.IsFailure || tenant is null)
        {
            return found.Error ?? AppointmentErrors.NotFound;
        }

        var (appointment, customer) = found.Value;
        var cancelled = appointment.Cancel(timeProvider.GetUtcNow().UtcDateTime, tenant.BookingPolicy.CancellationDeadline);
        if (cancelled.IsFailure)
        {
            return cancelled.Error;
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
            return AppointmentErrors.ConcurrencyConflict;
        }

        return AppointmentResponse.From(appointment, customer);
    }
}

internal sealed class RescheduleCustomerAppointmentCommandHandler(
    ITenantContext tenantContext,
    ITenantRepository tenants,
    SelfServiceAccess access,
    AppointmentMover mover) : ICommandHandler<RescheduleCustomerAppointmentCommand, AppointmentResponse>
{
    public async Task<Result<AppointmentResponse>> Handle(RescheduleCustomerAppointmentCommand command, CancellationToken cancellationToken)
    {
        var found = await access.FindAppointmentAsync(command.AppointmentId, command.ManageToken, cancellationToken);
        var tenant = await tenants.GetByIdAsync(tenantContext.RequiredTenantId(), cancellationToken);
        if (found.IsFailure || tenant is null)
        {
            return found.Error ?? AppointmentErrors.NotFound;
        }

        // Moving to a new date is like booking on it, so a guest's limit applies there (GST-006).
        var (appointment, customer) = found.Value;
        return await mover.MoveAsync(
            tenant, appointment, customer, command.StaffMemberId, command.StartUtc!.Value, command.Version, customer.IsGuest, cancellationToken);
    }
}
