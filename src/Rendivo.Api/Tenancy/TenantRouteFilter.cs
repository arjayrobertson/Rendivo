using Microsoft.AspNetCore.Authorization;
using Rendivo.Api.Auth;
using Rendivo.Api.Errors;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Auth;
using Rendivo.Application.Tenants;

namespace Rendivo.Api.Tenancy;

/// <summary>
/// Runs before every endpoint under <c>/t/{slug}</c> (AUTH-004): makes the tenant the slug names the current
/// tenant, or stops with <c>Tenant.NotFound</c> (TEN-006) or <c>Tenant.Suspended</c> (TEN-004). A signed-in endpoint
/// here also needs a token that names that tenant, or stops with <c>Auth.WrongTenant</c> (AUTH-010).
/// </summary>
/// <remarks>
/// Authorization runs before this filter, against the tenant the token names, which is why the token's tenant is
/// compared with the slug's here. Public endpoints ignore any token, so a signed-in user can browse other businesses.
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

        if (RequiresSignIn(httpContext.GetEndpoint())
            && !(Guid.TryParse(httpContext.User.FindFirst(RendivoClaims.TenantId)?.Value, out var tokenTenantId) && tokenTenantId == tenant.Value))
        {
            return AuthErrors.WrongTenant.ToProblem();
        }

        services.GetRequiredService<HttpTenantContext>().UseRouteTenant(tenant.Value);
        return await next(context);
    }

    private static bool RequiresSignIn(Endpoint? endpoint) =>
        endpoint is not null
        && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
        && endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Count > 0;
}
