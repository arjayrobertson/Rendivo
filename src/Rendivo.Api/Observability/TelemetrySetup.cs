using System.Diagnostics;
using System.Reflection;
using Microsoft.AspNetCore.Http.Features;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Rendivo.Application.Abstractions.Telemetry;
using Rendivo.Application.Abstractions.Tenancy;

namespace Rendivo.Api.Observability;

/// <summary>
/// Traces, metrics, and logs through OpenTelemetry (decision #88), exported over OTLP when
/// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set (OBS-001).
/// </summary>
internal static class TelemetrySetup
{
    public const string DefaultServiceName = "rendivo-api";

    /// <summary>The standard OpenTelemetry settings, read from configuration and so from environment variables.</summary>
    public const string OtlpEndpointSetting = "OTEL_EXPORTER_OTLP_ENDPOINT";

    public const string ServiceNameSetting = "OTEL_SERVICE_NAME";

    public static WebApplicationBuilder AddRendivoTelemetry(this WebApplicationBuilder builder)
    {
        // Serilog writes every log event to the console and to the OpenTelemetry provider, which is why it's the
        // only provider left: the default console provider would write each event twice.
        builder.Logging.ClearProviders();

        var version = typeof(TelemetrySetup).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(
                    builder.Configuration[ServiceNameSetting] is { Length: > 0 } name ? name : DefaultServiceName,
                    serviceVersion: version)
                .AddAttributes([new("deployment.environment.name", builder.Environment.EnvironmentName)]))
            .WithTracing(tracing => tracing
                .AddSource(RendivoTelemetry.Name)
                .AddAspNetCoreInstrumentation(options =>
                    // Probes call these every few seconds.
                    options.Filter = context => !context.Request.Path.StartsWithSegments("/health"))
                .AddSqlClientInstrumentation(options =>
                    // Only commands inside another span: a request, a command or query, or an outbox message. The
                    // outbox's polling every few seconds would otherwise be a trace of its own each time. Whether
                    // the command's span exists yet when this runs, it has a parent only if there was another span.
                    options.Filter = _ => Activity.Current is { } current
                        && (current.Kind != ActivityKind.Client || current.Parent is not null)))
            .WithMetrics(metrics => metrics
                .AddMeter(RendivoTelemetry.Name)
                .AddAspNetCoreInstrumentation()
                .AddSqlClientInstrumentation()
                .AddRuntimeInstrumentation())
            .WithLogging(configureBuilder: null, configureOptions: options => options.IncludeFormattedMessage = true);

        if (!string.IsNullOrWhiteSpace(builder.Configuration[OtlpEndpointSetting]))
        {
            telemetry.UseOtlpExporter();
        }

        return builder;
    }

    /// <summary>
    /// Names the business on each request's span (OBS-001). It runs after authentication and the tenant route filter,
    /// and before the request's services are disposed.
    /// </summary>
    public static IApplicationBuilder UseTenantOnRequestSpan(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            await next(context);
            if (context.Features.Get<IHttpActivityFeature>()?.Activity is { } activity
                && context.RequestServices.GetService<ITenantContext>()?.TenantId is { } tenantId)
            {
                activity.SetTag(RendivoTelemetry.Attributes.TenantId, tenantId);
            }
        });
}
