using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Rendivo.Infrastructure.Notifications;

namespace Rendivo.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Hosts the API in memory against the given SQL Server connection string. Emails are kept in <see cref="Emails"/>
/// instead of being sent, and each request gets its own client IP address unless it sets one.
/// </summary>
public sealed class RendivoApiFactory(string connectionString, string environment = "Testing")
    : WebApplicationFactory<Program>
{
    /// <summary>A connection string that fails fast, for tests that must not reach a database.</summary>
    public const string UnreachableDatabase =
        "Server=127.0.0.1,1;Database=Rendivo;User Id=sa;Password=unused;Connect Timeout=1;TrustServerCertificate=True";

    /// <summary>The key the test host signs and validates access tokens with.</summary>
    public const string SigningKey = "rendivo-integration-tests-signing-key-0123456789";

    public CapturedEmails Emails { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("ConnectionStrings:Rendivo", connectionString);
        builder.UseSetting("Jwt:SigningKey", SigningKey);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IEmailTransport>(Emails);
            services.AddSingleton<IStartupFilter, TestClientAddress>();
        });
    }
}
