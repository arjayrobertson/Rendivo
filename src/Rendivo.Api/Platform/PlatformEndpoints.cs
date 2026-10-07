using Rendivo.Api.Auth;
using Rendivo.Api.Errors;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Tenants;

namespace Rendivo.Api.Platform;

/// <summary>Endpoints for Rendivo operators (platform admins). They manage tenants, never the data inside them.</summary>
internal static class PlatformEndpoints
{
    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder app)
    {
        var tenants = app.MapGroup("/platform/tenants/{slug}")
            .WithTags("Platform")
            .RequireAuthorization(Policies.PlatformAdmin);

        tenants.MapPost("/suspend", Suspend)
            .WithName("SuspendTenant")
            .WithSummary("Suspend a business")
            .WithDescription(
                "Its public pages return `Tenant.Suspended` and it takes no new bookings. Its data is kept. "
                + "Suspending a suspended business changes nothing. Platform admins only.")
            .Produces<TenantStatusResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        tenants.MapPost("/reactivate", Reactivate)
            .WithName("ReactivateTenant")
            .WithSummary("Reactivate a business")
            .WithDescription("Makes a suspended business active again. Platform admins only.")
            .Produces<TenantStatusResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> Suspend(string slug, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var status = await dispatcher.Send(new SuspendTenantCommand(slug), cancellationToken);

        return status.ToHttpResult(TypedResults.Ok);
    }

    private static async Task<IResult> Reactivate(string slug, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var status = await dispatcher.Send(new ReactivateTenantCommand(slug), cancellationToken);

        return status.ToHttpResult(TypedResults.Ok);
    }
}
