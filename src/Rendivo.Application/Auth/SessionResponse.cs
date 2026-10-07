using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Auth;

/// <summary>
/// A signed-in session: an access token, the tenant it acts in, and every tenant the user can switch to.
/// </summary>
/// <param name="Tenant">The tenant the token names, or null if it names none (AUTH-002).</param>
/// <param name="Memberships">Every tenant the user belongs to, oldest first.</param>
public sealed record SessionResponse(
    string AccessToken,
    string TokenType,
    DateTime ExpiresAtUtc,
    SessionUserResponse User,
    MembershipResponse? Tenant,
    IReadOnlyList<MembershipResponse> Memberships);

public sealed record SessionUserResponse(Guid Id, string Email, bool IsPlatformAdmin);

public sealed record MembershipResponse(Guid TenantId, string Slug, string Name, TenantRole Role);
