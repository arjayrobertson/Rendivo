using Rendivo.Api.Auth;
using Rendivo.Application.Abstractions.Tenancy;

namespace Rendivo.Api.Tenancy;

/// <summary>
/// The tenant of the current request (decision #15): on public routes the tenant the slug names, set by
/// <see cref="TenantRouteFilter"/>; otherwise the tenant the signed-in user's token names.
/// </summary>
internal sealed class HttpTenantContext(IHttpContextAccessor httpContextAccessor) : ITenantContext
{
    private Guid? _routeTenantId;

    public Guid? TenantId => _routeTenantId ?? TokenTenantId;

    private Guid? TokenTenantId =>
        Guid.TryParse(httpContextAccessor.HttpContext?.User.FindFirst(RendivoClaims.TenantId)?.Value, out var tenantId)
            ? tenantId
            : null;

    public void UseRouteTenant(Guid tenantId) => _routeTenantId = tenantId;
}

internal static class TenancySetup
{
    public static IServiceCollection AddRendivoTenancy(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<HttpTenantContext>();
        services.AddScoped<ITenantContext>(provider => provider.GetRequiredService<HttpTenantContext>());

        return services;
    }
}
