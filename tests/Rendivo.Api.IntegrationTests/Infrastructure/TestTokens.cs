using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Rendivo.Api.IntegrationTests.Infrastructure;

/// <summary>Builds access tokens by hand, to test what the API accepts without signing in.</summary>
internal static class TestTokens
{
    public static string Create(
        Guid? tenantId = null,
        string? role = null,
        bool platformAdmin = false,
        DateTime? expiresAtUtc = null,
        string signingKey = RendivoApiFactory.SigningKey,
        string audience = "rendivo-api",
        bool signed = true)
    {
        var expires = expiresAtUtc ?? DateTime.UtcNow.AddHours(1);
        var claims = new Dictionary<string, object>
        {
            [JwtRegisteredClaimNames.Sub] = Guid.NewGuid().ToString(),
            [JwtRegisteredClaimNames.Email] = "someone@example.com",
        };

        if (tenantId is not null)
        {
            claims["tenant_id"] = tenantId.Value.ToString();
        }

        if (role is not null)
        {
            claims["role"] = role;
        }

        if (platformAdmin)
        {
            claims["platform_admin"] = "true";
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "rendivo",
            Audience = audience,
            IssuedAt = expires.AddHours(-1),
            NotBefore = expires.AddHours(-1),
            Expires = expires,
            Claims = claims,
            SigningCredentials = signed
                ? new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256)
                : null,
        });
    }
}
