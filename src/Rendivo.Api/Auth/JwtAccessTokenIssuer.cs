using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Rendivo.Application.Abstractions.Authentication;

namespace Rendivo.Api.Auth;

/// <summary>Issues HS256-signed JWTs that the API's JWT bearer authentication accepts.</summary>
internal sealed class JwtAccessTokenIssuer(IOptions<JwtOptions> options, TimeProvider timeProvider) : IAccessTokenIssuer
{
    private readonly JsonWebTokenHandler _handler = new();

    public AccessToken Issue(AccessTokenSubject subject)
    {
        var jwt = options.Value;

        // Token times are whole seconds, so the reported expiry matches the token's.
        var now = timeProvider.GetUtcNow().UtcDateTime;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
        var expiresAtUtc = now + jwt.AccessTokenLifetime;

        var claims = new Dictionary<string, object>
        {
            [JwtRegisteredClaimNames.Sub] = subject.UserId.ToString(),
            [JwtRegisteredClaimNames.Email] = subject.Email,
            [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString(),
        };

        if (subject is { TenantId: { } tenantId, Role: { } role })
        {
            claims[RendivoClaims.TenantId] = tenantId.ToString();
            claims[RendivoClaims.Role] = role.ToString();
        }

        if (subject.IsPlatformAdmin)
        {
            claims[RendivoClaims.PlatformAdmin] = "true";
        }

        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expiresAtUtc,
            Claims = claims,
            SigningCredentials = new SigningCredentials(jwt.CreateSigningKey(), SecurityAlgorithms.HmacSha256),
        });

        return new AccessToken(token, expiresAtUtc);
    }
}
