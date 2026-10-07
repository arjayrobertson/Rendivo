using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Tenants;

public interface ITenantMembershipRepository
{
    void Add(TenantMembership membership);

    /// <summary>The user's membership in the current tenant, if they have one.</summary>
    Task<TenantMembership?> GetInCurrentTenantAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// The user's memberships in every tenant, oldest first. This is the one lookup that deliberately crosses
    /// tenants: sign-in and switching tenant need it to know where the user may act (AUTH-001, AUTH-003).
    /// </summary>
    Task<IReadOnlyList<MembershipSummary>> ListForUserAcrossTenantsAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>A user's membership with the tenant details a session shows.</summary>
public sealed record MembershipSummary(Guid TenantId, string TenantSlug, string TenantName, TenantRole Role);
