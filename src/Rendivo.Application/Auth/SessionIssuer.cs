using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Tenants;
using Rendivo.Domain.Common;
using Rendivo.Domain.Tenants;
using Rendivo.Domain.Users;

namespace Rendivo.Application.Auth;

/// <summary>Starts a session for a user whose identity is already proven: chooses its tenant and issues the token.</summary>
internal sealed class SessionIssuer(
    ITenantMembershipRepository memberships,
    ITenantRepository tenants,
    IAccessTokenIssuer tokenIssuer)
{
    private const string BearerTokenType = "Bearer";

    /// <summary>
    /// Issues a token for the tenant <paramref name="tenantSlug"/> names, which the user must be a member of
    /// (AUTH-003). Without a slug, the token names the user's oldest membership, or no tenant if they have none
    /// (AUTH-002).
    /// </summary>
    public async Task<Result<SessionResponse>> StartAsync(User user, string? tenantSlug, CancellationToken cancellationToken)
    {
        var userMemberships = await memberships.ListForUserAcrossTenantsAsync(user.Id, cancellationToken);

        MembershipSummary? current;
        if (tenantSlug is null)
        {
            current = userMemberships.Count > 0 ? userMemberships[0] : null;
        }
        else if (!Slug.TryCreate(tenantSlug, out var slug))
        {
            return TenantErrors.NotFound;
        }
        else
        {
            current = userMemberships.FirstOrDefault(membership => membership.TenantSlug == slug.Value);
            if (current is null)
            {
                return await tenants.SlugExistsAsync(slug, cancellationToken)
                    ? AuthErrors.NotAMember
                    : TenantErrors.NotFound;
            }
        }

        return Issue(user, userMemberships, current);
    }

    /// <summary>Issues a token for a tenant the user has just become a member of, in a change already saved.</summary>
    public async Task<SessionResponse> StartInTenantAsync(User user, Guid tenantId, CancellationToken cancellationToken)
    {
        var userMemberships = await memberships.ListForUserAcrossTenantsAsync(user.Id, cancellationToken);

        return Issue(user, userMemberships, userMemberships.Single(membership => membership.TenantId == tenantId));
    }

    private SessionResponse Issue(User user, IReadOnlyList<MembershipSummary> userMemberships, MembershipSummary? current)
    {
        var token = tokenIssuer.Issue(new AccessTokenSubject(
            user.Id, user.Email.Value, user.IsPlatformAdmin, current?.TenantId, current?.Role));

        return new SessionResponse(
            token.Value,
            BearerTokenType,
            token.ExpiresAtUtc,
            new SessionUserResponse(user.Id, user.Email.Value, user.IsPlatformAdmin),
            current is null ? null : ToResponse(current),
            [.. userMemberships.Select(ToResponse)]);
    }

    private static MembershipResponse ToResponse(MembershipSummary membership) =>
        new(membership.TenantId, membership.TenantSlug, membership.TenantName, membership.Role);
}
