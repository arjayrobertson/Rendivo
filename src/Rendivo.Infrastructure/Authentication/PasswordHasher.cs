using Microsoft.AspNetCore.Identity;
using Rendivo.Application.Abstractions.Authentication;

namespace Rendivo.Infrastructure.Authentication;

/// <summary>
/// Hashes passwords with ASP.NET Core Identity's hasher: PBKDF2 with HMAC-SHA512, a random salt per password,
/// and 100,000 iterations. Older hashes are reported for rehashing when those settings change.
/// </summary>
internal sealed class PasswordHasher : IPasswordHasher
{
    private static readonly PasswordHasher<object> Hasher = new();

    // Identity's hasher takes a user object for custom implementations; the default one ignores it.
    private static readonly object NoUser = new();

    private static readonly string HashOfRandomPassword = Hasher.HashPassword(NoUser, Guid.NewGuid().ToString());

    public string Hash(string password) => Hasher.HashPassword(NoUser, password);

    public PasswordVerification Verify(string? passwordHash, string password)
    {
        if (passwordHash is null)
        {
            Hasher.VerifyHashedPassword(NoUser, HashOfRandomPassword, password);
            return PasswordVerification.Failed;
        }

        return Hasher.VerifyHashedPassword(NoUser, passwordHash, password) switch
        {
            PasswordVerificationResult.Success => PasswordVerification.Succeeded,
            PasswordVerificationResult.SuccessRehashNeeded => PasswordVerification.SucceededRehashNeeded,
            _ => PasswordVerification.Failed,
        };
    }
}
