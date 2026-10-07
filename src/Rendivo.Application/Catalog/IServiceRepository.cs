using Rendivo.Domain.Catalog;

namespace Rendivo.Application.Catalog;

/// <summary>The current tenant's services.</summary>
public interface IServiceRepository
{
    Task<Service?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Services ordered by name; inactive ones only when <paramref name="includeInactive"/> is set.</summary>
    Task<IReadOnlyList<Service>> ListAsync(bool includeInactive, CancellationToken cancellationToken);

    /// <summary>Which of <paramref name="ids"/> are services of the current tenant.</summary>
    Task<IReadOnlySet<Guid>> FindExistingIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    void Add(Service service);
}
