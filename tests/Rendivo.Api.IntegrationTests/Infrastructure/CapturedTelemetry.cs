using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.AspNetCore.Mvc.Testing;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Rendivo.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Keeps the spans and logs the API exports (OBS-001). Instrumentation listens to every host in the test run, so tests
/// find theirs by trace: a client from <see cref="CreateTracedClient"/> sends every request in one trace.
/// </summary>
public sealed class CapturedTelemetry
{
    private readonly ConcurrentQueue<Activity> _spans = new();
    private readonly ConcurrentQueue<CapturedLog> _logs = new();

    internal BaseExporter<Activity> CreateSpanExporter() => new Exporter<Activity>(span => _spans.Enqueue(span));

    // Log records are reused once exported, so they're copied.
    internal BaseExporter<LogRecord> CreateLogExporter() => new Exporter<LogRecord>(record => _logs.Enqueue(new CapturedLog(
        record.TraceId,
        record.FormattedMessage ?? record.Body ?? string.Empty,
        [.. (record.Attributes ?? []).Select(attribute => $"{attribute.Key}={attribute.Value}")],
        record.Exception?.ToString())));

    /// <summary>A client whose requests all carry a <c>traceparent</c> in <paramref name="traceId"/>.</summary>
    public static HttpClient CreateTracedClient(WebApplicationFactory<Program> api, ActivityTraceId traceId) =>
        api.CreateDefaultClient(new TraceParentHandler(traceId));

    /// <summary>Every span exported so far, by any test.</summary>
    public IReadOnlyList<Activity> AllSpans => [.. _spans];

    public IReadOnlyList<Activity> Spans(ActivityTraceId traceId) => [.. _spans.Where(span => span.TraceId == traceId)];

    public IReadOnlyList<CapturedLog> Logs(ActivityTraceId traceId) => [.. _logs.Where(log => log.TraceId == traceId)];

    /// <summary>Waits for a span that matches, since spans end, and are exported, after the response.</summary>
    public async Task<Activity> WaitForSpanAsync(Func<Activity, bool> match, string description)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            if (_spans.FirstOrDefault(match) is { } span)
            {
                return span;
            }

            DateTime.UtcNow.ShouldBeLessThan(deadline, $"No span was exported for {description}.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Waits for the server span of the request to <paramref name="path"/> in <paramref name="traceId"/>.</summary>
    public Task<Activity> WaitForRequestSpanAsync(ActivityTraceId traceId, string method, string path) =>
        WaitForSpanAsync(
            span => span.TraceId == traceId
                && span.Kind == ActivityKind.Server
                && Equals(span.GetTagItem("http.request.method"), method)
                && Equals(span.GetTagItem("url.path"), path),
            $"{method} {path}");

    private sealed class Exporter<T>(Action<T> export) : BaseExporter<T>
        where T : class
    {
        public override ExportResult Export(in Batch<T> batch)
        {
            foreach (var item in batch)
            {
                export(item);
            }

            return ExportResult.Success;
        }
    }

    private sealed class TraceParentHandler(ActivityTraceId traceId) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Add("traceparent", $"00-{traceId.ToHexString()}-{ActivitySpanId.CreateRandom().ToHexString()}-01");
            return base.SendAsync(request, cancellationToken);
        }
    }
}

/// <summary>A log record as exported: its message, and its attributes as <c>key=value</c>.</summary>
public sealed record CapturedLog(ActivityTraceId TraceId, string Message, IReadOnlyList<string> Attributes, string? Exception);
