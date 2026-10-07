using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Tenants;

/// <summary>Tenants are platform-wide records, so these lookups aren't limited to the current tenant.</summary>
public interface ITenantRepository
{
    Task<Tenant?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<Tenant?> GetBySlugAsync(Slug slug, CancellationToken cancellationToken);

    Task<bool> SlugExistsAsync(Slug slug, CancellationToken cancellationToken);

    void Add(Tenant tenant);
}
