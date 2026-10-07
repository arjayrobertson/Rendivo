namespace Rendivo.Application.Abstractions.Data;

/// <summary>Saves the changes made through the repositories in one transaction.</summary>
public interface IUnitOfWork
{
    /// <exception cref="UniqueConstraintException">
    /// A unique index rejected the change, for example because a simultaneous request took the same slug first.
    /// </exception>
    /// <exception cref="ConcurrencyConflictException">A changed record was changed by another request since it was read.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
