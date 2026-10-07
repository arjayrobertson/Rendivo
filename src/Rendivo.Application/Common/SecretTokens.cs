using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Rendivo.Application.Common;

/// <summary>
/// Secrets handed out once, such as staff invitation codes and manage links: 256 random bits, of which only a SHA-256
/// hash is stored.
/// </summary>
internal static class SecretTokens
{
    public static (string Token, string Hash) Create()
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        return (token, Hash(token));
    }

    // A fast hash is enough: the token is random and long, so it can't be guessed from its hash.
    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token.Trim())));

    public static bool Matches(string token, string hash) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Hash(token)), Encoding.UTF8.GetBytes(hash));
}
