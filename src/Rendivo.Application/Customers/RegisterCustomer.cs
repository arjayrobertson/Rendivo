using FluentValidation;
using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Application.Auth;
using Rendivo.Application.Booking;
using Rendivo.Application.Tenants;
using Rendivo.Application.Users;
using Rendivo.Domain.Common;
using Rendivo.Domain.Customers;
using Rendivo.Domain.Tenants;
using Rendivo.Domain.Users;

namespace Rendivo.Application.Customers;

/// <summary>
/// Creates a customer account at the business in the URL, or adds the business to an existing account, which needs
/// its password, and signs in to it (F-049, AUTH-012). The business's customer with the same email becomes the
/// account's; its bookings show once the account's email is verified (AUTH-013).
/// </summary>
public sealed record RegisterCustomerCommand(string Name, string Email, string? Phone, string Password)
    : ICommand<SessionResponse>, IPersonDetails;

internal sealed class RegisterCustomerCommandValidator : AbstractValidator<RegisterCustomerCommand>
{
    public RegisterCustomerCommandValidator()
    {
        CustomerDetailsRules.Add(this, "your", phoneRequired: false);

        RuleFor(command => command.Password)
            .NotEmpty().WithMessage("Enter a password.")
            .Length(PasswordPolicy.MinLength, PasswordPolicy.MaxLength)
            .WithMessage($"Use {PasswordPolicy.MinLength} to {PasswordPolicy.MaxLength} characters.");
    }
}

internal sealed class RegisterCustomerCommandHandler(
    ITenantContext tenantContext,
    IUserRepository users,
    ITenantMembershipRepository memberships,
    ICustomerRepository customers,
    IPasswordHasher passwordHasher,
    IUnitOfWork unitOfWork,
    SessionIssuer sessions,
    TimeProvider timeProvider) : ICommandHandler<RegisterCustomerCommand, SessionResponse>
{
    public async Task<Result<SessionResponse>> Handle(RegisterCustomerCommand command, CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.RequiredTenantId();
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var email = EmailAddress.Create(command.Email);

        var user = await users.GetByEmailAsync(email, cancellationToken);
        if (user is null)
        {
            user = User.Create(email, passwordHasher.Hash(command.Password), nowUtc);
            users.Add(user);
        }
        else
        {
            // Like registering a business (TEN-001): an existing account joins only with its password.
            var verification = passwordHasher.Verify(user.PasswordHash, command.Password);
            if (verification == PasswordVerification.Failed)
            {
                return AuthErrors.InvalidCredentials;
            }

            if (verification == PasswordVerification.SucceededRehashNeeded)
            {
                user.ChangePasswordHash(passwordHasher.Hash(command.Password));
            }

            // Owners and staff book customers in through the owner booking; a user has one role per business.
            if (await memberships.GetInCurrentTenantAsync(user.Id, cancellationToken) is not null)
            {
                return CustomerErrors.AlreadyRegistered;
            }
        }

        memberships.Add(TenantMembership.Create(tenantId, user.Id, TenantRole.Customer, nowUtc));

        // One customer per email at a business: a guest or an owner's customer with this email becomes the account's.
        // Their details stay as they are, since the account's email may not be verified yet.
        var customer = await customers.GetByEmailAsync(email, cancellationToken);
        if (customer is null)
        {
            customer = Customer.Create(tenantId, command.Name, email, command.Phone, nowUtc);
            customers.Add(customer);
        }

        customer.LinkAccount(user.Id);
        if (user.IsEmailVerified)
        {
            customer.MarkEmailVerified(nowUtc);
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintException)
        {
            // A simultaneous registration with this email saved first.
            return CustomerErrors.AlreadyRegistered;
        }

        return await sessions.StartInTenantAsync(user, tenantId, cancellationToken);
    }
}
