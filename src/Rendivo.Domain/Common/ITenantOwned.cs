namespace Rendivo.Domain.Common;

/// <summary>
/// A record that belongs to one tenant (TEN-003). Queries on it only see the current tenant's records, and every
/// index on it starts with <see cref="TenantId"/>.
/// </summary>
public interface ITenantOwned
{
    Guid TenantId { get; }
}
