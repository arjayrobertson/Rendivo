using Rendivo.Domain.Common;

namespace Rendivo.Domain.Tenants;

/// <summary>A user's role in one tenant. A user has at most one membership per tenant (AUTH-001).</summary>
public sealed class TenantMembership : Entity, ITenantOwned
{
    private TenantMembership(Guid id, Guid tenantId, Guid userId, TenantRole role, DateTime createdAtUtc)
        : base(id)
    {
        TenantId = tenantId;
        UserId = userId;
        Role = role;
        CreatedAtUtc = createdAtUtc;
    }

    // For EF Core.
    private TenantMembership()
    {
    }

    public Guid TenantId { get; private set; }

    public Guid UserId { get; private set; }

    public TenantRole Role { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public static TenantMembership Create(Guid tenantId, Guid userId, TenantRole role, DateTime nowUtc) =>
        new(NewId(), tenantId, userId, role, nowUtc);
}
