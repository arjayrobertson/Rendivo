using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Rendivo.Infrastructure.Database;
using Rendivo.Infrastructure.Health;

namespace Rendivo.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Rendivo";

    /// <summary>Tag for checks that must pass before the API receives traffic.</summary>
    public const string ReadyTag = "ready";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = GetConnectionString(configuration);

        services.AddHealthChecks()
            .AddCheck(
                "sqlserver",
                new SqlServerHealthCheck(connectionString),
                tags: [ReadyTag],
                timeout: TimeSpan.FromSeconds(5));

        return services;
    }

    /// <summary>
    /// Creates the database at startup if it doesn't exist. For Development only, until EF Core migrations
    /// replace it in milestone 1A.
    /// </summary>
    public static IServiceCollection AddDevelopmentDatabaseCreation(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = GetConnectionString(configuration);

        services.AddHostedService(provider => new DevelopmentDatabaseCreator(
            connectionString,
            provider.GetRequiredService<ILogger<DevelopmentDatabaseCreator>>()));

        return services;
    }

    private static string GetConnectionString(IConfiguration configuration) =>
        configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");
}
