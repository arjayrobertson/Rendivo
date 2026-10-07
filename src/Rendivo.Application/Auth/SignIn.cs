using FluentValidation;
using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Users;
using Rendivo.Domain.Common;
using Rendivo.Domain.Users;

namespace Rendivo.Application.Auth;

/// <summary>Signs in with email and password (F-010), optionally straight into the tenant <paramref name="TenantSlug"/> names.</summary>
public sealed record SignInCommand(string Email, string Password, string? TenantSlug) : ICommand<SessionResponse>;

internal sealed class SignInCommandValidator : AbstractValidator<SignInCommand>
{
    public SignInCommandValidator()
    {
        RuleFor(command => command.Email).NotEmpty().WithMessage("Enter your email address.");
        RuleFor(command => command.Password).NotEmpty().WithMessage("Enter your password.");
    }
}

internal sealed class SignInCommandHandler(
    IUserRepository users,
    IPasswordHasher passwordHasher,
    IUnitOfWork unitOfWork,
    SessionIssuer sessions) : ICommandHandler<SignInCommand, SessionResponse>
{
    public async Task<Result<SessionResponse>> Handle(SignInCommand command, CancellationToken cancellationToken)
    {
        var user = EmailAddress.TryCreate(command.Email, out var email)
            ? await users.GetByEmailAsync(email, cancellationToken)
            : null;

        // Verify even without an account, so a wrong email and a wrong password look the same (AUTH-007).
        var verification = passwordHasher.Verify(user?.PasswordHash, command.Password);
        if (user is null || verification == PasswordVerification.Failed)
        {
            return AuthErrors.InvalidCredentials;
        }

        if (verification == PasswordVerification.SucceededRehashNeeded)
        {
            user.ChangePasswordHash(passwordHasher.Hash(command.Password));
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await sessions.StartAsync(user, command.TenantSlug, cancellationToken);
    }
}
