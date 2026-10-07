namespace Rendivo.Domain.Tenants;

public enum TenantStatus
{
    Active,

    /// <summary>Suspended by a platform admin (TEN-004).</summary>
    Suspended,
}
