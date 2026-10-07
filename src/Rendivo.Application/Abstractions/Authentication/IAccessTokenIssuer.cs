using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Abstractions.Authentication;

/// <summary>Issues the signed access tokens that identify a user, and the one tenant they act in (AUTH-002).</summary>
public interface IAccessTokenIssuer
{
    AccessToken Issue(AccessTokenSubject subject);
}

/// <summary>Who a token is for. <see cref="TenantId"/> and <see cref="Role"/> are null for a token that names no tenant.</summary>
public sealed record AccessTokenSubject(Guid UserId, string Email, bool IsPlatformAdmin, Guid? TenantId, TenantRole? Role);

public sealed record AccessToken(string Value, DateTime ExpiresAtUtc);
