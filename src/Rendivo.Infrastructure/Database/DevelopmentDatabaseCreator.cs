using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Rendivo.Infrastructure.Database;

/// <summary>
/// Development only, until EF Core migrations arrive in milestone 1A: creates the configured database if it
/// doesn't exist, so the API works against a fresh SQL Server. Retries while SQL Server is starting, and never
/// stops the API from running without a database.
/// </summary>
internal sealed partial class DevelopmentDatabaseCreator(
    string connectionString,
    ILogger<DevelopmentDatabaseCreator> logger) : BackgroundService
{
    private const int MaxAttempts = 12;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var databaseName = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        if (string.IsNullOrEmpty(databaseName) || databaseName.Equals("master", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var server = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master", ConnectTimeout = 5 };

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                if (await CreateIfMissingAsync(server.ConnectionString, databaseName, stoppingToken))
                {
                    LogCreated(databaseName);
                }

                return;
            }
            catch (SqlException ex) when (attempt < MaxAttempts)
            {
                LogRetrying(databaseName, attempt, MaxAttempts, ex.Message);
                await Task.Delay(RetryDelay, stoppingToken);
            }
            catch (SqlException ex)
            {
                LogGaveUp(ex, databaseName, MaxAttempts);
            }
        }
    }

    private static async Task<bool> CreateIfMissingAsync(
        string serverConnectionString,
        string databaseName,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(serverConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            IF DB_ID(@name) IS NOT NULL
                SELECT CAST(0 AS bit);
            ELSE
            BEGIN
                DECLARE @sql nvarchar(max) = N'CREATE DATABASE ' + QUOTENAME(@name);
                EXEC (@sql);
                SELECT CAST(1 AS bit);
            END
            """;
        command.Parameters.AddWithValue("@name", databaseName);

        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Created database {DatabaseName}")]
    private partial void LogCreated(string databaseName);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Cannot reach SQL Server to create database {DatabaseName} (attempt {Attempt} of {MaxAttempts}): {Reason}")]
    private partial void LogRetrying(string databaseName, int attempt, int maxAttempts, string reason);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Gave up creating database {DatabaseName} after {MaxAttempts} attempts; the API runs without it")]
    private partial void LogGaveUp(Exception exception, string databaseName, int maxAttempts);
}
