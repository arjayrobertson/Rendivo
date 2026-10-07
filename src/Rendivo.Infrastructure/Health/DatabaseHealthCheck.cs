using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Rendivo.Infrastructure.Database;

namespace Rendivo.Infrastructure.Health;

/// <summary>Reports whether the Rendivo database is reachable and has every migration this build expects.</summary>
internal sealed class DatabaseHealthCheck(RendivoDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var pending = await db.Database.GetPendingMigrationsAsync(cancellationToken);

            return pending.Any()
                ? new HealthCheckResult(context.Registration.FailureStatus, "The database is missing migrations.")
                : HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException or OperationCanceledException)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "Cannot reach SQL Server.", ex);
        }
    }
}
