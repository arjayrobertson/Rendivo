using Microsoft.IdentityModel.JsonWebTokens;
using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Domain.Tenants;

namespace Rendivo.Api.Auth;

internal sealed class HttpCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    public Guid? UserId =>
        Guid.TryParse(httpContextAccessor.HttpContext?.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var userId)
            ? userId
            : null;

    public TenantRole? Role =>
        Enum.TryParse<TenantRole>(httpContextAccessor.HttpContext?.User.FindFirst(RendivoClaims.Role)?.Value, out var role)
            ? role
            : null;
}
