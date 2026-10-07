using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Application.Auth;
using Rendivo.Application.Tenants;
using Rendivo.Application.Users;
using Rendivo.Domain.Common;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;
using Rendivo.Domain.Users;

namespace Rendivo.Application.Staff;

/// <summary>
/// Creates a one-time code a staff member uses to sign in (F-026, AUTH-011). It replaces any unused code for them.
/// </summary>
public sealed record CreateStaffInvitationCommand(Guid StaffMemberId) : ICommand<StaffInvitationResponse>;

/// <summary>
/// Uses an invitation code at the business in the URL: links the staff member to the account with
/// <paramref name="Email"/>, creating it if it's new; an existing account needs its password (AUTH-011).
/// </summary>
public sealed record AcceptStaffInvitationCommand(string Code, string Email, string Password) : ICommand<SessionResponse>;

/// <summary>Invitation codes: 256 random bits, of which only a SHA-256 hash is stored.</summary>
internal static class InvitationCodes
{
    public static (string Code, string Hash) Create()
    {
        var code = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        return (code, Hash(code));
    }

    // A fast hash is enough: the code is random and long, so it can't be guessed from its hash.
    public static string Hash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim())));
}

internal sealed class AcceptStaffInvitationCommandValidator : AbstractValidator<AcceptStaffInvitationCommand>
{
    public AcceptStaffInvitationCommandValidator()
    {
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(command => command.Code).NotEmpty().WithMessage("Enter the invitation code.");

        RuleFor(command => command.Email)
            .NotEmpty().WithMessage("Enter an email address.")
            .Must(email => EmailAddress.TryCreate(email, out _)).WithMessage("Enter a valid email address.");

        RuleFor(command => command.Password)
            .NotEmpty().WithMessage("Enter a password.")
            .Length(PasswordPolicy.MinLength, PasswordPolicy.MaxLength)
            .WithMessage($"Use {PasswordPolicy.MinLength} to {PasswordPolicy.MaxLength} characters.");
    }
}

internal sealed class CreateStaffInvitationCommandHandler(
    ITenantContext tenantContext,
    IStaffMemberRepository staff,
    IStaffInvitationRepository invitations,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<CreateStaffInvitationCommand, StaffInvitationResponse>
{
    public async Task<Result<StaffInvitationResponse>> Handle(CreateStaffInvitationCommand command, CancellationToken cancellationToken)
    {
        var staffMember = await staff.GetByIdAsync(command.StaffMemberId, cancellationToken);
        if (staffMember is null)
        {
            return StaffErrors.NotFound;
        }

        if (staffMember.UserId is not null)
        {
            return StaffErrors.AlreadyHasAccount;
        }

        await invitations.RemoveUnusedAsync(staffMember.Id, cancellationToken);
        var (code, codeHash) = InvitationCodes.Create();
        var invitation = StaffInvitation.Create(
            tenantContext.RequiredTenantId(), staffMember.Id, codeHash, timeProvider.GetUtcNow().UtcDateTime);
        invitations.Add(invitation);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new StaffInvitationResponse(staffMember.Id, code, invitation.ExpiresAtUtc);
    }
}

internal sealed class AcceptStaffInvitationCommandHandler(
    ITenantContext tenantContext,
    IStaffInvitationRepository invitations,
    IStaffMemberRepository staff,
    IUserRepository users,
    ITenantMembershipRepository memberships,
    IPasswordHasher passwordHasher,
    IUnitOfWork unitOfWork,
    SessionIssuer sessions,
    TimeProvider timeProvider) : ICommandHandler<AcceptStaffInvitationCommand, SessionResponse>
{
    public async Task<Result<SessionResponse>> Handle(AcceptStaffInvitationCommand command, CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var tenantId = tenantContext.RequiredTenantId();

        // Only the business in the URL is searched, so a code from another business isn't found (TEN-005).
        var invitation = await invitations.GetByCodeHashAsync(InvitationCodes.Hash(command.Code), cancellationToken);
        var staffMember = invitation is not null && invitation.CanBeAcceptedAt(nowUtc)
            ? await staff.GetByIdAsync(invitation.StaffMemberId, cancellationToken)
            : null;
        // A linked staff member means another request used this invitation after it was read: it works once.
        if (invitation is null || staffMember is null || staffMember.UserId is not null)
        {
            return StaffErrors.InvitationInvalid;
        }

        var user = await users.GetByEmailAsync(EmailAddress.Create(command.Email), cancellationToken);
        if (user is null)
        {
            user = User.Create(EmailAddress.Create(command.Email), passwordHasher.Hash(command.Password), nowUtc);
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

            if (await staff.GetByUserIdAsync(user.Id, cancellationToken) is not null)
            {
                return StaffErrors.AccountInUse;
            }
        }

        // An owner keeps the Owner role when they also work as staff.
        if (await memberships.GetInCurrentTenantAsync(user.Id, cancellationToken) is null)
        {
            memberships.Add(TenantMembership.Create(tenantId, user.Id, TenantRole.Staff, nowUtc));
        }

        staffMember.LinkAccount(user.Id);
        invitation.Accept(nowUtc);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // A simultaneous request used the same code first: it works once.
            return StaffErrors.InvitationInvalid;
        }

        return await sessions.StartInTenantAsync(user, tenantId, cancellationToken);
    }
}
