using Rendivo.Api.Auth;
using Rendivo.Application.Abstractions.Tenancy;

namespace Rendivo.Api.Tenancy;

/// <summary>
/// The tenant of the current request (decision #15): on public routes the tenant the slug names, set by
/// <see cref="TenantRouteFilter"/>; otherwise the tenant the signed-in user's token names. Work for another tenant,
/// such as handling a domain event, chooses it in a scope of its own (<see cref="ITenantSelector"/>).
/// </summary>
internal sealed class HttpTenantContext(IHttpContextAccessor httpContextAccessor) : ITenantContext, ITenantSelector
{
    private Guid? _routeTenantId;

    public Guid? TenantId => _routeTenantId ?? TokenTenantId;

    private Guid? TokenTenantId =>
        Guid.TryParse(httpContextAccessor.HttpContext?.User.FindFirst(RendivoClaims.TenantId)?.Value, out var tenantId)
            ? tenantId
            : null;

    public void UseRouteTenant(Guid tenantId) => _routeTenantId = tenantId;

    void ITenantSelector.Use(Guid tenantId) => UseRouteTenant(tenantId);
}

internal static class TenancySetup
{
    public static IServiceCollection AddRendivoTenancy(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<HttpTenantContext>();
        services.AddScoped<ITenantContext>(provider => provider.GetRequiredService<HttpTenantContext>());
        services.AddScoped<ITenantSelector>(provider => provider.GetRequiredService<HttpTenantContext>());

        return services;
    }
}
