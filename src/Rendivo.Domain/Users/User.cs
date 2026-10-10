using Rendivo.Domain.Common;

namespace Rendivo.Domain.Users;

/// <summary>
/// A Rendivo account. Accounts are global, not owned by a tenant; a user takes part in tenants through
/// memberships (AUTH-001).
/// </summary>
public sealed class User : Entity
{
    private User(Guid id, EmailAddress email, string passwordHash, DateTime createdAtUtc)
        : base(id)
    {
        Email = email;
        PasswordHash = passwordHash;
        CreatedAtUtc = createdAtUtc;
    }

    // For EF Core.
    private User()
    {
        Email = null!;
        PasswordHash = null!;
    }

    public EmailAddress Email { get; private set; }

    public string PasswordHash { get; private set; }

    /// <summary>
    /// Whether the user operates Rendivo itself. Granted by operators in the database only; no endpoint can set it.
    /// </summary>
    public bool IsPlatformAdmin { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>When the user proved they receive mail at <see cref="Email"/>, or null if they haven't (AUTH-013).</summary>
    public DateTime? EmailVerifiedAtUtc { get; private set; }

    public bool IsEmailVerified => EmailVerifiedAtUtc is not null;

    public static User Create(EmailAddress email, string passwordHash, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrEmpty(passwordHash);

        return new User(NewId(), email, passwordHash, nowUtc);
    }

    /// <summary>Replaces the stored hash, for example when the hashing algorithm's settings are strengthened.</summary>
    public void ChangePasswordHash(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrEmpty(passwordHash);

        PasswordHash = passwordHash;
    }

    /// <summary>Records that the user proved they receive mail at their email (AUTH-013). The first time is kept.</summary>
    public void MarkEmailVerified(DateTime nowUtc)
    {
        if (EmailVerifiedAtUtc is not null)
        {
            return;
        }

        EmailVerifiedAtUtc = nowUtc;
        Raise(new AccountEmailVerified(Id, nowUtc));
    }
}
