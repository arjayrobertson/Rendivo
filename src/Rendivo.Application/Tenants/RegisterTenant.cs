using FluentValidation;
using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Auth;
using Rendivo.Application.Users;
using Rendivo.Domain.Common;
using Rendivo.Domain.Tenants;
using Rendivo.Domain.Users;

namespace Rendivo.Application.Tenants;

/// <summary>
/// Registers a business and makes the registering user its owner, then signs them in to it (F-001, TEN-001).
/// </summary>
/// <param name="Slug">The web address; made from <paramref name="BusinessName"/> when null.</param>
/// <param name="TimeZoneId">IANA time zone ID; <see cref="TimeZones.Default"/> when null.</param>
/// <param name="Email">A new account's email, or an existing account's, which then needs its password.</param>
public sealed record RegisterTenantCommand(
    string BusinessName,
    string? Slug,
    string? TimeZoneId,
    string Email,
    string Password) : ICommand<SessionResponse>;

internal sealed class RegisterTenantCommandValidator : AbstractValidator<RegisterTenantCommand>
{
    public RegisterTenantCommandValidator()
    {
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(command => command.BusinessName)
            .NotEmpty().WithMessage("Enter the business name.")
            .Must(name => name.Trim().Length <= Tenant.NameMaxLength).WithMessage(TenantValidationMessages.Name);

        RuleFor(command => command.Slug)
            .Must(slug => Slug.TryCreate(slug, out _))
            .WithMessage(TenantValidationMessages.Slug)
            .When(command => command.Slug is not null);

        RuleFor(command => command.Slug)
            .Must((command, _) => Slug.FromName(command.BusinessName) is not null)
            .WithMessage("Choose a web address for the business. One can't be made from its name.")
            .When(command => command.Slug is null && !string.IsNullOrWhiteSpace(command.BusinessName));

        RuleFor(command => command.TimeZoneId)
            .Must(TimeZones.IsValidId)
            .WithMessage(TenantValidationMessages.TimeZone)
            .When(command => command.TimeZoneId is not null);

        RuleFor(command => command.Email)
            .NotEmpty().WithMessage("Enter an email address.")
            .Must(email => EmailAddress.TryCreate(email, out _)).WithMessage("Enter a valid email address.");

        RuleFor(command => command.Password)
            .NotEmpty().WithMessage("Enter a password.")
            .Length(PasswordPolicy.MinLength, PasswordPolicy.MaxLength)
            .WithMessage($"Use {PasswordPolicy.MinLength} to {PasswordPolicy.MaxLength} characters.");
    }
}

internal sealed class RegisterTenantCommandHandler(
    ITenantRepository tenants,
    ITenantMembershipRepository memberships,
    IUserRepository users,
    IPasswordHasher passwordHasher,
    IUnitOfWork unitOfWork,
    SessionIssuer sessions,
    TimeProvider timeProvider) : ICommandHandler<RegisterTenantCommand, SessionResponse>
{
    public async Task<Result<SessionResponse>> Handle(RegisterTenantCommand command, CancellationToken cancellationToken)
    {
        var slug = command.Slug is null ? Slug.FromName(command.BusinessName)! : Slug.Create(command.Slug);
        if (await tenants.SlugExistsAsync(slug, cancellationToken))
        {
            return TenantErrors.SlugTaken;
        }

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
            // The email already has an account (AUTH-001). Only someone who knows its password may add a business to it.
            var verification = passwordHasher.Verify(user.PasswordHash, command.Password);
            if (verification == PasswordVerification.Failed)
            {
                return AuthErrors.InvalidCredentials;
            }

            if (verification == PasswordVerification.SucceededRehashNeeded)
            {
                user.ChangePasswordHash(passwordHasher.Hash(command.Password));
            }
        }

        var tenant = Tenant.Register(command.BusinessName, slug, command.TimeZoneId ?? TimeZones.Default, nowUtc);
        tenants.Add(tenant);
        memberships.Add(TenantMembership.Create(tenant.Id, user.Id, TenantRole.Owner, nowUtc));
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintException)
        {
            // A simultaneous registration saved first. By the time the index rejects this one, the other has
            // committed, so the check now sees its slug (TEN-002). Any other clash stays a generic conflict.
            if (await tenants.SlugExistsAsync(slug, cancellationToken))
            {
                return TenantErrors.SlugTaken;
            }

            throw;
        }

        return await sessions.StartInTenantAsync(user, tenant.Id, cancellationToken);
    }
}
