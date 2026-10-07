using FluentValidation;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Application.Catalog;
using Rendivo.Application.Staff;
using Rendivo.Application.Tenants;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Catalog;
using Rendivo.Domain.Common;
using Rendivo.Domain.Customers;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;
using Rendivo.Domain.Users;

namespace Rendivo.Application.Booking;

/// <summary>
/// An owner books an appointment for a customer, such as a walk-in or a phone booking (F-041, Q-06). It's
/// confirmed at once, without email verification. The customer is found by email, or added.
/// </summary>
public sealed record BookAppointmentCommand(Guid? ServiceId, Guid? StaffMemberId, DateTime? StartUtc, CustomerDetails? Customer)
    : ICommand<AppointmentResponse>;

public sealed record CustomerDetails(string Name, string Email, string? Phone);

internal sealed class BookAppointmentCommandValidator : AbstractValidator<BookAppointmentCommand>
{
    public BookAppointmentCommandValidator()
    {
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(command => command.ServiceId).NotNull().WithMessage("Choose a service.");
        RuleFor(command => command.StaffMemberId).NotNull().WithMessage("Choose a staff member.");
        RuleFor(command => command.StartUtc).ValidStartUtc();
        RuleFor(command => command.Customer).NotNull().WithMessage("Enter the customer's details.");
        RuleFor(command => command.Customer!).ChildRules(customer =>
        {
            customer.RuleLevelCascadeMode = CascadeMode.Stop;
            customer.RuleFor(details => details.Name)
                .NotEmpty().WithMessage("Enter the customer's name.")
                .Must(name => name.Trim().Length <= Domain.Customers.Customer.NameMaxLength)
                .WithMessage($"Use at most {Domain.Customers.Customer.NameMaxLength} characters.");
            customer.RuleFor(details => details.Email)
                .NotEmpty().WithMessage("Enter the customer's email address.")
                .Must(email => EmailAddress.TryCreate(email, out _)).WithMessage("Enter a valid email address.");
            customer.RuleFor(details => details.Phone)
                .MaximumLength(Domain.Customers.Customer.PhoneMaxLength)
                .WithMessage($"Use at most {Domain.Customers.Customer.PhoneMaxLength} characters.");
        }).When(command => command.Customer is not null);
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
    ITenantContext tenantContext,
    ITenantRepository tenants,
    IServiceRepository services,
    IStaffMemberRepository staff,
    ICustomerRepository customers,
    IAppointmentRepository appointments,
    BookingSchedule schedule,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<BookAppointmentCommand, AppointmentResponse>
{
    public async Task<Result<AppointmentResponse>> Handle(BookAppointmentCommand command, CancellationToken cancellationToken)
    {
        var tenant = await tenants.GetByIdAsync(tenantContext.RequiredTenantId(), cancellationToken);
        var service = await services.GetByIdAsync(command.ServiceId!.Value, cancellationToken);
        var staffMember = await staff.GetByIdAsync(command.StaffMemberId!.Value, cancellationToken);
        if (tenant is null)
        {
            return TenantErrors.NotFound;
        }

        // A suspended tenant takes no new bookings (TEN-004).
        if (tenant.IsSuspended)
        {
            return TenantErrors.Suspended;
        }

        if (service is null)
        {
            return ServiceErrors.NotFound;
        }

        if (staffMember is null)
        {
            return StaffErrors.NotFound;
        }

        if (!Offers(staffMember, service))
        {
            return BookingErrors.ServiceNotOffered;
        }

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

    /// <summary>The staff member offers the service, and both are active (BKG-004).</summary>
    internal static bool Offers(StaffMember staffMember, Service service) =>
        service.IsActive
        && staffMember.IsActive
        && staffMember.Services.Any(assignment => assignment.ServiceId == service.Id);
}
