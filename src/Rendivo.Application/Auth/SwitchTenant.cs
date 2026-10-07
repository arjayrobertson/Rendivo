using FluentValidation;
using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Users;
using Rendivo.Domain.Common;

namespace Rendivo.Application.Auth;

/// <summary>Issues the signed-in user a new token for another tenant they belong to (F-011, AUTH-003).</summary>
public sealed record SwitchTenantCommand(string TenantSlug) : ICommand<SessionResponse>;

internal sealed class SwitchTenantCommandValidator : AbstractValidator<SwitchTenantCommand>
{
    public SwitchTenantCommandValidator()
    {
        RuleFor(command => command.TenantSlug).NotEmpty().WithMessage("Choose the business to switch to.");
    }
}

internal sealed class SwitchTenantCommandHandler(
    ICurrentUser currentUser,
    IUserRepository users,
    SessionIssuer sessions) : ICommandHandler<SwitchTenantCommand, SessionResponse>
{
    public async Task<Result<SessionResponse>> Handle(SwitchTenantCommand command, CancellationToken cancellationToken)
    {
        var user = currentUser.UserId is { } userId
            ? await users.GetByIdAsync(userId, cancellationToken)
            : null;
        if (user is null)
        {
            return AuthErrors.Unauthenticated;
        }

        return await sessions.StartAsync(user, command.TenantSlug, cancellationToken);
    }
}
