using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Requests;
using Rendivo.Domain.Tenants;

namespace Rendivo.Api.Auth;

internal static class AuthenticationSetup
{
    /// <summary>JWT bearer authentication, the token issuer, and the authorization <see cref="Policies"/>.</summary>
    public static IServiceCollection AddRendivoAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .Validate(
                options => Encoding.UTF8.GetByteCount(options.SigningKey) >= JwtOptions.MinSigningKeyBytes,
                $"Jwt:SigningKey must be at least {JwtOptions.MinSigningKeyBytes} bytes. "
                + "Outside Development, set it with the Jwt__SigningKey environment variable.")
            .Validate(options => options.AccessTokenLifetime > TimeSpan.Zero, "Jwt:AccessTokenLifetime must be positive.")
            .ValidateOnStart();

        services.AddSingleton<IAccessTokenIssuer, JwtAccessTokenIssuer>();
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();
        services.AddScoped<IClientAddress, HttpClientAddress>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = jwt.CreateSigningKey(),
                    ValidateIssuerSigningKey = true,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    NameClaimType = JwtRegisteredClaimNames.Sub,
                    RoleClaimType = RendivoClaims.Role,
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.SignedIn, policy => policy.RequireAuthenticatedUser())
            .AddPolicy(Policies.TenantOwner, policy => policy
                .RequireAuthenticatedUser()
                .RequireClaim(RendivoClaims.TenantId)
                .RequireRole(nameof(TenantRole.Owner)))
            .AddPolicy(Policies.TenantStaff, policy => policy
                .RequireAuthenticatedUser()
                .RequireClaim(RendivoClaims.TenantId)
                .RequireRole(nameof(TenantRole.Owner), nameof(TenantRole.Staff)))
            .AddPolicy(Policies.TenantCustomer, policy => policy
                .RequireAuthenticatedUser()
                .RequireClaim(RendivoClaims.TenantId)
                .RequireRole(nameof(TenantRole.Customer)))
            .AddPolicy(Policies.PlatformAdmin, policy => policy
                .RequireAuthenticatedUser()
                .RequireClaim(RendivoClaims.PlatformAdmin, "true"));

        return services;
    }
}
