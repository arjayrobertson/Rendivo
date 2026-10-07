using Rendivo.Domain.Users;

namespace Rendivo.Application.Users;

public interface IUserRepository
{
    Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Finds the account with this normalized email (AUTH-006).</summary>
    Task<User?> GetByEmailAsync(EmailAddress email, CancellationToken cancellationToken);

    void Add(User user);
}
