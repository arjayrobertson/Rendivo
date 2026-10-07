using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Rendivo.Api.IntegrationTests.Infrastructure;

/// <summary>Hosts the API in memory against the given SQL Server connection string.</summary>
public sealed class RendivoApiFactory(string connectionString, string environment = "Testing")
    : WebApplicationFactory<Program>
{
    /// <summary>A connection string that fails fast, for tests that must not reach a database.</summary>
    public const string UnreachableDatabase =
        "Server=127.0.0.1,1;Database=Rendivo;User Id=sa;Password=unused;Connect Timeout=1;TrustServerCertificate=True";

    /// <summary>The key the test host signs and validates access tokens with.</summary>
    public const string SigningKey = "rendivo-integration-tests-signing-key-0123456789";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("ConnectionStrings:Rendivo", connectionString);
        builder.UseSetting("Jwt:SigningKey", SigningKey);
    }
}
