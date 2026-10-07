using Rendivo.Domain.Common;

namespace Rendivo.Application.Abstractions.Data;

/// <summary>Saves the changes made through the repositories in one transaction.</summary>
public interface IUnitOfWork
{
    /// <exception cref="UniqueConstraintException">
    /// A unique index rejected the change, for example because a simultaneous request took the same slug first.
    /// </exception>
    /// <exception cref="ConcurrencyConflictException">A changed record was changed by another request since it was read.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Runs <paramref name="work"/> in one transaction: committed when it succeeds, rolled back when it fails or throws.
    /// Locks from <see cref="IScheduleLock"/> are held until it ends.
    /// </summary>
    Task<Result<T>> InTransactionAsync<T>(Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken);
}
