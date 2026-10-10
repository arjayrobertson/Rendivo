using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;
using Rendivo.Infrastructure.Notifications;

namespace Rendivo.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Hosts the API in memory against the given SQL Server connection string. Emails are kept in <see cref="Emails"/>
/// instead of being sent, spans and logs in <see cref="Telemetry"/>, and each request gets its own client IP address
/// unless it sets one. <paramref name="settings"/> override configuration, such as <c>Customers:AccountLinking</c>.
/// </summary>
public sealed class RendivoApiFactory(
    string connectionString,
    string environment = "Testing",
    IReadOnlyDictionary<string, string>? settings = null)
    : WebApplicationFactory<Program>
{
    /// <summary>A connection string that fails fast, for tests that must not reach a database.</summary>
    public const string UnreachableDatabase =
        "Server=127.0.0.1,1;Database=Rendivo;User Id=sa;Password=unused;Connect Timeout=1;TrustServerCertificate=True";

    /// <summary>The key the test host signs and validates access tokens with.</summary>
    public const string SigningKey = "rendivo-integration-tests-signing-key-0123456789";

    /// <summary>The key the test host encrypts outbox messages with.</summary>
    public const string OutboxPayloadKey = "wb4w89jTAP1FN1xniI65bn0BBXhSELzu14GvMJ0MRfU=";

    /// <summary>The secret the test host's payment notifications are signed with.</summary>
    public const string PaymentWebhookSecret = "rendivo-integration-tests-webhook-secret-0123456789";

    public CapturedEmails Emails { get; } = new();

    /// <summary>The spans and logs the API exports, which would otherwise go to <c>OTEL_EXPORTER_OTLP_ENDPOINT</c>.</summary>
    public CapturedTelemetry Telemetry { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("ConnectionStrings:Rendivo", connectionString);
        builder.UseSetting("Jwt:SigningKey", SigningKey);
        builder.UseSetting("Outbox:PayloadKey", OutboxPayloadKey);
        builder.UseSetting("Payments:WebhookSecret", PaymentWebhookSecret);

        // Failed emails are retried within a test's patience (NTF-003).
        builder.UseSetting("Outbox:PollInterval", "00:00:00.200");
        builder.UseSetting("Outbox:RetryDelay", "00:00:00.200");
        foreach (var (key, value) in settings ?? new Dictionary<string, string>())
        {
            builder.UseSetting(key, value);
        }
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IEmailTransport>(Emails);
            services.AddSingleton<IStartupFilter, TestClientAddress>();
            services.ConfigureOpenTelemetryTracerProvider(tracing =>
                tracing.AddProcessor(new SimpleActivityExportProcessor(Telemetry.CreateSpanExporter())));
            services.ConfigureOpenTelemetryLoggerProvider(logging =>
                logging.AddProcessor(new SimpleLogRecordExportProcessor(Telemetry.CreateLogExporter())));
        });
    }
}
