namespace Rendivo.Application.Abstractions.Authentication;

public interface IPasswordHasher
{
    string Hash(string password);

    /// <summary>
    /// Checks <paramref name="password"/> against <paramref name="passwordHash"/>. With a null hash, for an account
    /// that doesn't exist, it does the same work and fails, so response times don't reveal which emails have accounts.
    /// </summary>
    PasswordVerification Verify(string? passwordHash, string password);
}

public enum PasswordVerification
{
    Failed,
    Succeeded,

    /// <summary>The password is correct, but its hash uses outdated settings and should be replaced.</summary>
    SucceededRehashNeeded,
}
