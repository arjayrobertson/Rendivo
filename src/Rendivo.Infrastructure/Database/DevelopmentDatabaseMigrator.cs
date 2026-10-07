using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Rendivo.Infrastructure.Database;

/// <summary>
/// Development only: applies EF Core migrations at startup, creating the database if it's missing (decision #24).
/// Retries while SQL Server is starting, and never stops the API, which reports not ready until the schema is current.
/// </summary>
internal sealed partial class DevelopmentDatabaseMigrator(
    IServiceScopeFactory scopeFactory,
    ILogger<DevelopmentDatabaseMigrator> logger) : BackgroundService
{
    private const int MaxAttempts = 12;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                await MigrateAsync(stoppingToken);
                return;
            }
            catch (SqlException exception) when (attempt < MaxAttempts)
            {
                LogRetrying(attempt, MaxAttempts, exception.Message);
                await Task.Delay(RetryDelay, stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception);
                return;
            }
        }
    }

    private async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<RendivoDbContext>().Database;

        var pending = (await database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        if (pending.Count == 0)
        {
            return;
        }

        await database.MigrateAsync(cancellationToken);
        LogMigrated(database.GetDbConnection().Database, pending.Count, string.Join(", ", pending));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied {Count} migration(s) to database {DatabaseName}: {Migrations}")]
    private partial void LogMigrated(string databaseName, int count, string migrations);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Cannot reach SQL Server to apply migrations (attempt {Attempt} of {MaxAttempts}): {Reason}")]
    private partial void LogRetrying(int attempt, int maxAttempts, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not apply migrations; the API runs, but isn't ready")]
    private partial void LogFailed(Exception exception);
}
