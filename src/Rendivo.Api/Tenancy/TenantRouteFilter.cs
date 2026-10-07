using Rendivo.Api.Errors;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Tenants;

namespace Rendivo.Api.Tenancy;

/// <summary>
/// Runs before every endpoint under <c>/t/{slug}</c> (AUTH-004): makes the tenant the slug names the current
/// tenant, or stops with <c>Tenant.NotFound</c> (TEN-006) or <c>Tenant.Suspended</c> (TEN-004).
/// </summary>
/// <remarks>
/// Authorization runs before this filter, against the tenant the token names. Every route here is public today.
/// The first signed-in route here must also require that the token names the slug's tenant (AUTH-010, milestone 1D).
/// </remarks>
internal sealed class TenantRouteFilter : IEndpointFilter
{
    public const string RoutePrefix = "/t/{slug}";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var httpContext = context.HttpContext;
        var services = httpContext.RequestServices;
        var slug = httpContext.GetRouteValue("slug") as string ?? string.Empty;

        var tenant = await services.GetRequiredService<IDispatcher>()
            .Query(new ResolveTenantQuery(slug), httpContext.RequestAborted);
        if (tenant.IsFailure)
        {
            return tenant.Error.ToProblem();
        }

        services.GetRequiredService<HttpTenantContext>().UseRouteTenant(tenant.Value);
        return await next(context);
    }
}
