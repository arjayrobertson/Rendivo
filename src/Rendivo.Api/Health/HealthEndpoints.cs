using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Rendivo.Infrastructure;

namespace Rendivo.Api.Health;

public static class HealthEndpoints
{
    /// <summary>
    /// <c>/health/live</c>: the process is up; runs no checks.
    /// <c>/health/ready</c>: SQL Server is reachable and the database has every migration.
    /// </summary>
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false })
            .AllowAnonymous();
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(DependencyInjection.ReadyTag),
        }).AllowAnonymous();

        return app;
    }
}
