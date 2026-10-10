using FluentValidation;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Notifications;
using Rendivo.Application.Common;
using Rendivo.Application.Payments;
using Rendivo.Application.Verification;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Common;
using Rendivo.Domain.Customers;
using Rendivo.Domain.Payments;
using Rendivo.Domain.Users;
using Rendivo.Domain.Verification;

namespace Rendivo.Application.Booking;

/// <summary>
/// A guest books for themselves at the business in the URL (F-044). The booking is <c>Pending</c> until the guest
/// enters the code emailed to them (GST-002), and pays the service's deposit if it has one (DEP-002). A guest may
/// hold only so many bookings a day (GST-003).
/// </summary>
public sealed record BookAsGuestCommand(Guid? ServiceId, Guid? StaffMemberId, DateTime? StartUtc, GuestDetails? Guest)
    : ICommand<AppointmentResponse>;

/// <param name="Phone">Required for guests (GST-001).</param>
public sealed record GuestDetails(string Name, string Email, string? Phone) : IPersonDetails;

/// <summary>
/// A signed-in customer books for themselves (F-041). It's <c>Confirmed</c> if their account's email is verified,
/// otherwise <c>Pending</c> until they enter the code emailed to them (STS-005, AUTH-013); and <c>Pending</c> until the
/// service's deposit is paid, if it has one (DEP-002).
/// </summary>
public sealed record BookAsCustomerCommand(Guid? ServiceId, Guid? StaffMemberId, DateTime? StartUtc) : ICommand<AppointmentResponse>;

internal sealed class GuestDetailsValidator : AbstractValidator<GuestDetails>
{
    public GuestDetailsValidator() => CustomerDetailsRules.Add(this, "your", phoneRequired: true);
}

internal sealed class BookAsGuestCommandValidator : AbstractValidator<BookAsGuestCommand>
{
    public BookAsGuestCommandValidator()
    {
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(command => command.ServiceId).NotNull().WithMessage("Choose a service.");
        RuleFor(command => command.StaffMemberId).NotNull().WithMessage("Choose a staff member.");
        RuleFor(command => command.StartUtc).ValidStartUtc();
        RuleFor(command => command.Guest).NotNull().WithMessage("Enter your details.");
        RuleFor(command => command.Guest!).SetValidator(new GuestDetailsValidator()).When(command => command.Guest is not null);
    }
}

internal sealed class BookAsCustomerCommandValidator : AbstractValidator<BookAsCustomerCommand>
{
    public BookAsCustomerCommandValidator()
    {
        RuleFor(command => command.ServiceId).NotNull().WithMessage("Choose a service.");
        RuleFor(command => command.StaffMemberId).NotNull().WithMessage("Choose a staff member.");
        RuleFor(command => command.StartUtc).ValidStartUtc();
    }
}

internal sealed class BookAsGuestCommandHandler(BookingTargets targets, SelfBookingDesk desk)
    : ICommandHandler<BookAsGuestCommand, AppointmentResponse>
{
    public async Task<Result<AppointmentResponse>> Handle(BookAsGuestCommand command, CancellationToken cancellationToken)
    {
        var target = await targets.FindAsync(command.ServiceId!.Value, command.StaffMemberId!.Value, cancellationToken);
        if (target.IsFailure)
        {
            return target.Error;
        }

        if (target.Value.Tenant.BookingPolicy.MaxGuestBookingsPerDay == 0)
        {
            return BookingErrors.GuestBookingDisabled;
        }

        return await desk.BookAsync(target.Value, command.StartUtc!.Value, SelfBooker.AsGuest(command.Guest!), cancellationToken);
    }
}

internal sealed class BookAsCustomerCommandHandler(BookingTargets targets, SelfServiceAccess access, SelfBookingDesk desk)
    : ICommandHandler<BookAsCustomerCommand, AppointmentResponse>
{
    public async Task<Result<AppointmentResponse>> Handle(BookAsCustomerCommand command, CancellationToken cancellationToken)
    {
        // An unverified account can book; verifying the booking's code verifies the account (AUTH-013).
        var current = await access.CurrentCustomerAsync(requireVerifiedEmail: false, cancellationToken);
        if (current.IsFailure)
        {
            return current.Error;
        }

        var target = await targets.FindAsync(command.ServiceId!.Value, command.StaffMemberId!.Value, cancellationToken);
        if (target.IsFailure)
        {
            return target.Error;
        }

        var (customer, account) = current.Value;
        return await desk.BookAsync(target.Value, command.StartUtc!.Value, SelfBooker.AsCustomer(customer, account), cancellationToken);
    }
}

/// <summary>Who books for themselves: a guest giving their details, or a signed-in customer.</summary>
internal sealed record SelfBooker(GuestDetails? Guest, Customer? Customer, User? Account)
{
    public static SelfBooker AsGuest(GuestDetails guest) => new(guest, null, null);

    public static SelfBooker AsCustomer(Customer customer, User account) => new(null, customer, account);

    public EmailAddress Email => Customer?.Email ?? EmailAddress.Create(Guest!.Email);

    /// <summary>Guest bookings are limited per day (GST-003).</summary>
    public bool IsGuest => Guest is not null;

    /// <summary>Guests always verify their email; customers until their account's email is verified (STS-005).</summary>
    public bool MustVerifyEmail => Account is not { IsEmailVerified: true };
}

/// <summary>Books for guests and customers: the checks, the pending booking and its code, and the emails.</summary>
internal sealed class SelfBookingDesk(
    BookingSchedule schedule,
    ICustomerRepository customers,
    IAppointmentRepository appointments,
    IPaymentRepository payments,
    VerificationCodeIssuer codes,
    INotificationOutbox notifications,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<Result<AppointmentResponse>> BookAsync(
        BookingTarget target,
        DateTime startUtc,
        SelfBooker booker,
        CancellationToken cancellationToken)
    {
        var (tenant, service, staffMember) = target;

        return await unitOfWork.InTransactionAsync<AppointmentResponse>(
            async transactionToken =>
            {
                // The guest's day first, then the staff days (CON-003), then the code sends.
                if (booker.IsGuest)
                {
                    await schedule.LockGuestDayAsync(tenant, booker.Email, startUtc, transactionToken);
                }

                await schedule.LockAsync(
                    BookingSchedule.DaysOf(tenant, staffMember.Id, startUtc, startUtc + service.Duration + service.Buffer),
                    transactionToken);

                var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
                var broken = await schedule.CheckAsync(
                    tenant, staffMember, service.Duration, service.Buffer, startUtc, ignoreAppointmentId: null, nowUtc, transactionToken);
                if (broken is not null)
                {
                    return Result<AppointmentResponse>.Failure(broken);
                }

                var customer = booker.Customer ?? await customers.GetByEmailAsync(booker.Email, transactionToken);
                if (booker.IsGuest && customer is not null
                    && await schedule.CheckGuestLimitAsync(tenant, customer.Id, startUtc, null, nowUtc, transactionToken) is { } limited)
                {
                    return Result<AppointmentResponse>.Failure(limited);
                }

                if (customer is null)
                {
                    var guest = booker.Guest!;
                    customer = Customer.Create(tenant.Id, guest.Name, booker.Email, guest.Phone, nowUtc);
                    customers.Add(customer);
                }

                // Pending while its email is to be verified or its deposit paid (STS-005, DEP-002).
                var appointment = Appointment.BookForCustomer(
                    tenant.Id, staffMember.Id, service, customer.Id, startUtc, nowUtc, booker.MustVerifyEmail);
                appointments.Add(appointment);
                if (appointment.IsAwaitingDeposit)
                {
                    payments.Add(Payment.ForDeposit(tenant.Id, appointment.Id, appointment.DepositAmount, nowUtc));
                }

                if (appointment.IsAwaitingCode)
                {
                    var issued = await codes.IssueAsync(
                        customer.Email,
                        ipAddress => VerificationCode.ForAppointment(tenant.Id, customer.Email, appointment.Id, ipAddress, nowUtc),
                        nowUtc,
                        transactionToken);
                    if (issued.IsFailure)
                    {
                        return Result<AppointmentResponse>.Failure(issued.Error);
                    }

                    var notification = new VerificationCodeNotification(
                        customer.Email.Value, customer.Name, target.Business, issued.Value.PlainCode, issued.Value.Code.ExpiresAtUtc, target.Details(appointment));
                    notifications.Add(notification);
                }

                if (appointment.Status == AppointmentStatus.Confirmed)
                {
                    var (manageToken, manageTokenHash) = SecretTokens.Create();
                    appointment.SetManageTokenHash(manageTokenHash);
                    var notification = new BookingConfirmedNotification(
                        customer.Email.Value, customer.Name, target.Business, target.Details(appointment), manageToken);
                    notifications.Add(notification);
                }

                // The email is saved with the booking, and sent once it's committed (NTF-003).
                await unitOfWork.SaveChangesAsync(transactionToken);
                return AppointmentResponse.From(appointment, customer);
            },
            cancellationToken);
    }
}
