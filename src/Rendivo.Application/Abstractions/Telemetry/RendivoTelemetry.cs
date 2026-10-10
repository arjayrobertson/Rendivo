using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Rendivo.Application.Abstractions.Telemetry;

/// <summary>
/// Rendivo's own spans and metrics (OBS-001, OBS-003), under one name the host subscribes to. Attributes never carry
/// personal data or secrets (OBS-004): businesses, appointments, and messages are named by ID.
/// </summary>
public static class RendivoTelemetry
{
    /// <summary>The name of the activity source and the meter.</summary>
    public const string Name = "Rendivo";

    public static readonly ActivitySource ActivitySource = new(Name);

    /// <summary>Span and metric attributes.</summary>
    public static class Attributes
    {
        /// <summary>The OpenTelemetry attribute for why an operation failed: an error code from § 8, or an exception type.</summary>
        public const string ErrorType = "error.type";

        public const string TenantId = "rendivo.tenant.id";

        /// <summary>Whether a cached copy answered, such as availability's (AVL-008).</summary>
        public const string CacheHit = "rendivo.cache.hit";

        /// <summary>A command or query, such as <c>BookAsGuest</c>.</summary>
        public const string UseCase = "rendivo.use_case";

        /// <summary><c>command</c> or <c>query</c>.</summary>
        public const string UseCaseKind = "rendivo.use_case.kind";

        public const string OutboxMessageId = "rendivo.outbox.message.id";

        /// <summary>Such as <c>Notification.VerificationCode</c> or <c>DomainEvent.AppointmentBooked</c>.</summary>
        public const string OutboxMessageType = "rendivo.outbox.message.type";

        public const string OutboxAttempt = "rendivo.outbox.attempt";

        /// <summary><c>sent</c>, <c>failed</c> (to be retried), or <c>abandoned</c>.</summary>
        public const string OutboxOutcome = "rendivo.outbox.outcome";

        /// <summary>Such as <c>staff-day</c> or <c>guest-day</c>.</summary>
        public const string LockKind = "rendivo.lock.kind";

        /// <summary><c>acquired</c> or <c>timed_out</c>.</summary>
        public const string LockOutcome = "rendivo.lock.outcome";
    }
}

/// <summary>
/// Rendivo's metrics (OBS-003), on a meter from the host's <see cref="IMeterFactory"/>. Durations are in seconds, as
/// OpenTelemetry recommends.
/// </summary>
public sealed class RendivoMetrics
{
    public const string UseCaseDuration = "rendivo.use_case.duration";
    public const string OutboxMessages = "rendivo.outbox.messages";
    public const string OutboxLag = "rendivo.outbox.lag";
    public const string LockWait = "rendivo.lock.wait";

    private readonly Histogram<double> _useCaseDuration;
    private readonly Counter<long> _outboxMessages;
    private readonly Histogram<double> _outboxLag;
    private readonly Histogram<double> _lockWait;

    public RendivoMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(RendivoTelemetry.Name);
        _useCaseDuration = meter.CreateHistogram<double>(
            UseCaseDuration, "s", "How long commands and queries take, and how they end: error.type is the error code of one that fails.");
        _outboxMessages = meter.CreateCounter<long>(
            OutboxMessages, "{message}", "Attempts to send outbox messages, by type and outcome.");
        _outboxLag = meter.CreateHistogram<double>(
            OutboxLag, "s", "How late an outbox message is sent after it was due, by type.");
        _lockWait = meter.CreateHistogram<double>(
            LockWait, "s", "How long a request waits for a booking lock, by kind and outcome.");
    }

    public void RecordUseCase(string useCase, string kind, TimeSpan duration, string? errorType)
    {
        var tags = new TagList
        {
            { RendivoTelemetry.Attributes.UseCase, useCase },
            { RendivoTelemetry.Attributes.UseCaseKind, kind },
        };
        if (errorType is not null)
        {
            tags.Add(RendivoTelemetry.Attributes.ErrorType, errorType);
        }

        _useCaseDuration.Record(duration.TotalSeconds, tags);
    }

    public void RecordOutboxMessage(string messageType, string outcome) =>
        _outboxMessages.Add(
            1,
            new KeyValuePair<string, object?>(RendivoTelemetry.Attributes.OutboxMessageType, messageType),
            new KeyValuePair<string, object?>(RendivoTelemetry.Attributes.OutboxOutcome, outcome));

    public void RecordOutboxLag(string messageType, TimeSpan lag) =>
        _outboxLag.Record(
            Math.Max(lag.TotalSeconds, 0),
            new KeyValuePair<string, object?>(RendivoTelemetry.Attributes.OutboxMessageType, messageType));

    public void RecordLockWait(string kind, string outcome, TimeSpan wait) =>
        _lockWait.Record(
            wait.TotalSeconds,
            new KeyValuePair<string, object?>(RendivoTelemetry.Attributes.LockKind, kind),
            new KeyValuePair<string, object?>(RendivoTelemetry.Attributes.LockOutcome, outcome));
}
