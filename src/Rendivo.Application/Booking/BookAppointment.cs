using FluentValidation;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Common;
using Rendivo.Domain.Customers;
using Rendivo.Domain.Users;

namespace Rendivo.Application.Booking;

/// <summary>
/// An owner books an appointment for a customer, such as a walk-in or a phone booking (F-048, Q-06). It's
/// confirmed at once, without email verification. The customer is found by email, or added.
/// </summary>
public sealed record BookAppointmentCommand(Guid? ServiceId, Guid? StaffMemberId, DateTime? StartUtc, CustomerDetails? Customer)
    : ICommand<AppointmentResponse>;

public sealed record CustomerDetails(string Name, string Email, string? Phone) : IPersonDetails;

/// <summary>Who a booking is for.</summary>
public interface IPersonDetails
{
    string Name { get; }

    string Email { get; }

    string? Phone { get; }
}

internal sealed class BookAppointmentCommandValidator : AbstractValidator<BookAppointmentCommand>
{
    public BookAppointmentCommandValidator()
    {
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(command => command.ServiceId).NotNull().WithMessage("Choose a service.");
        RuleFor(command => command.StaffMemberId).NotNull().WithMessage("Choose a staff member.");
        RuleFor(command => command.StartUtc).ValidStartUtc();
        RuleFor(command => command.Customer).NotNull().WithMessage("Enter the customer's details.");
        RuleFor(command => command.Customer!)
            .SetValidator(new CustomerDetailsValidator())
            .When(command => command.Customer is not null);
    }
}

/// <summary>The details of an owner's customer. The phone number is optional.</summary>
internal sealed class CustomerDetailsValidator : AbstractValidator<CustomerDetails>
{
    public CustomerDetailsValidator() => CustomerDetailsRules.Add(this, "the customer's", phoneRequired: false);
}

/// <summary>A person's name, email, and phone number (GST-001).</summary>
internal static class CustomerDetailsRules
{
    /// <param name="whose">Whose details the messages ask for, such as "your".</param>
    public static void Add<T>(AbstractValidator<T> validator, string whose, bool phoneRequired)
        where T : IPersonDetails
    {
        validator.RuleLevelCascadeMode = CascadeMode.Stop;

        validator.RuleFor(details => details.Name)
            .NotEmpty().WithMessage($"Enter {whose} name.")
            .Must(name => name.Trim().Length <= Customer.NameMaxLength)
            .WithMessage($"Use at most {Customer.NameMaxLength} characters.");
        validator.RuleFor(details => details.Email)
            .NotEmpty().WithMessage($"Enter {whose} email address.")
            .Must(email => EmailAddress.TryCreate(email, out _)).WithMessage("Enter a valid email address.");
        validator.RuleFor(details => details.Phone)
            .NotEmpty().WithMessage($"Enter {whose} phone number.")
            .When(_ => phoneRequired);
        validator.RuleFor(details => details.Phone)
            .Must(phone => phone!.Trim().Length <= Customer.PhoneMaxLength)
            .WithMessage($"Use at most {Customer.PhoneMaxLength} characters.")
            .When(details => details.Phone is not null);
    }
}

internal static class BookingValidation
{
    public static void ValidStartUtc<T>(this IRuleBuilder<T, DateTime?> rule) => rule
        .NotNull().WithMessage("Choose a start time.")
        .Must(start => start!.Value.Kind == DateTimeKind.Utc)
        .WithMessage("Use a UTC time ending in Z, such as 2026-10-19T01:00:00Z.");

    public static void ValidVersion<T>(this IRuleBuilder<T, string?> rule) => rule
        .Must(version => version is null || TryDecode(version, out _))
        .WithMessage("Use the version from the appointment you're changing.");

    public static bool TryDecode(string? version, out byte[] rowVersion)
    {
        rowVersion = [];
        if (version is null)
        {
            return false;
        }

        var buffer = new byte[version.Length];
        if (!Convert.TryFromBase64String(version, buffer, out var length) || length == 0)
        {
            return false;
        }

        rowVersion = buffer[..length];
        return true;
    }
}

internal sealed class BookAppointmentCommandHandler(
    BookingTargets targets,
    ICustomerRepository customers,
    IAppointmentRepository appointments,
    BookingSchedule schedule,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<BookAppointmentCommand, AppointmentResponse>
{
    public async Task<Result<AppointmentResponse>> Handle(BookAppointmentCommand command, CancellationToken cancellationToken)
    {
        var found = await targets.FindAsync(command.ServiceId!.Value, command.StaffMemberId!.Value, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var (tenant, service, staffMember) = found.Value;
        var startUtc = command.StartUtc!.Value;
        var details = command.Customer!;
        return await unitOfWork.InTransactionAsync<AppointmentResponse>(
            async transactionToken =>
            {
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

                var email = EmailAddress.Create(details.Email);
                var customer = await customers.GetByEmailAsync(email, transactionToken);
                if (customer is null)
                {
                    customer = Customer.Create(tenant.Id, details.Name, email, details.Phone, nowUtc);
                    customers.Add(customer);
                }

                var appointment = Appointment.Book(tenant.Id, staffMember.Id, service, customer.Id, startUtc, nowUtc);
                appointments.Add(appointment);
                await unitOfWork.SaveChangesAsync(transactionToken);

                return AppointmentResponse.From(appointment, customer);
            },
            cancellationToken);
    }
}
