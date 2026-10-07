namespace Rendivo.Api.Tenancy;

internal static class TenantRoutes
{
    /// <summary>A group under <c>/t/{slug}</c>; its endpoints act in the tenant the slug names (AUTH-004).</summary>
    public static RouteGroupBuilder MapTenantRoute(this IEndpointRouteBuilder app) =>
        app.MapGroup(TenantRouteFilter.RoutePrefix).AddEndpointFilter<TenantRouteFilter>();
}

internal static class EndpointConventions
{
    /// <summary>Documents the responses every signed-in endpoint can give: no valid token, or a role that isn't allowed.</summary>
    public static RouteHandlerBuilder ProducesAuthProblems(this RouteHandlerBuilder builder) => builder
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden);
}
