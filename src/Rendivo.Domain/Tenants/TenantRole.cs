namespace Rendivo.Domain.Tenants;

/// <summary>A user's role in a tenant (docs/specification.md § 3.1). There is no Manager role in Phase 1 (Q-11).</summary>
public enum TenantRole
{
    Owner,
    Staff,
    Customer,
}
