using Rendivo.Api.Auth;
using Rendivo.Api.Errors;
using Rendivo.Api.Tenancy;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Dashboard;

namespace Rendivo.Api.Dashboard;

/// <summary>The business's statistics, for owners (F-025).</summary>
internal static class DashboardEndpoints
{
    public static IEndpointRouteBuilder MapDashboardEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/dashboard", Get)
            .WithTags("Dashboard")
            .RequireAuthorization(Policies.TenantOwner)
            .WithName("GetDashboard")
            .WithSummary("Get the business's statistics")
            .WithDescription(
                "For the local dates `from` to `to` (yyyy-MM-dd, at most 366 days; default: the 30 days ending today): "
                + "totals with the no-show rate and completed revenue, each date's appointments, and staff members by booked "
                + "hours. Appointments count on the date they start. Owners only.")
            .Produces<DashboardResponse>()
            .ProducesValidationProblem()
            .ProducesAuthProblems();

        return app;
    }

    private static async Task<IResult> Get(DateOnly? from, DateOnly? to, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetDashboardQuery(from, to), cancellationToken)).ToHttpResult(TypedResults.Ok);
}
