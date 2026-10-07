using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace Rendivo.Api.Auth;

/// <summary>Settings for the access tokens the API issues and accepts (configuration section <c>Jwt</c>).</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>HMAC-SHA256 needs a key of at least 256 bits.</summary>
    public const int MinSigningKeyBytes = 32;

    public string Issuer { get; set; } = "rendivo";

    public string Audience { get; set; } = "rendivo-api";

    /// <summary>
    /// The secret that signs tokens. Development has one in appsettings.Development.json; every other environment
    /// must set it, for example with the <c>Jwt__SigningKey</c> environment variable.
    /// </summary>
    public string SigningKey { get; set; } = string.Empty;

    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromHours(1);

    internal SymmetricSecurityKey CreateSigningKey() => new(Encoding.UTF8.GetBytes(SigningKey));
}
