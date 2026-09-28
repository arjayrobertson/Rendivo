using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Rendivo.Infrastructure.Health;

namespace Rendivo.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Rendivo";

    /// <summary>Tag for checks that must pass before the API receives traffic.</summary>
    public const string ReadyTag = "ready";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddHealthChecks()
            .AddCheck(
                "sqlserver",
                new SqlServerHealthCheck(connectionString),
                tags: [ReadyTag],
                timeout: TimeSpan.FromSeconds(5));

        return services;
    }
}
