using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rendivo.Application.Abstractions.Notifications;
using Rendivo.Application.Abstractions.Telemetry;
using Rendivo.Infrastructure.Database;
using Rendivo.Infrastructure.Notifications;

namespace Rendivo.Infrastructure.Outbox;

/// <summary>
/// Sends outbox messages, emails or domain events for their handlers, and records how it went (NTF-003). A failed
/// send is retried after a delay that doubles each time, until the message expires; then it's abandoned. Payloads are
/// removed once a message is sent or abandoned. Each attempt is a span, and is counted with how late it was (OBS-002,
/// OBS-003).
/// </summary>
internal sealed partial class OutboxSender(
    RendivoDbContext db,
    OutboxPayloadProtector protector,
    EmailNotificationSender emails,
    DomainEventDispatcher domainEvents,
    IOptions<OutboxOptions> options,
    RendivoMetrics metrics,
    TimeProvider timeProvider,
    ILogger<OutboxSender> logger)
{
    private const string Sent = "sent";
    private const string Failed = "failed";
    private const string Abandoned = "abandoned";

    /// <summary>
    /// How long a sender holds the messages it takes: long enough to send them (the SMTP timeout is 10 seconds). If
    /// it stops before recording how it went, another sender takes them when the lease ends.
    /// </summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(15);

    /// <summary>Sends the messages this request saved. The request holds them from when they were added.</summary>
    public async Task SendAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var messages = await db.OutboxMessages.AsNoTracking()
            .Where(message => ids.Contains(message.Id) && message.Status == OutboxMessageStatus.Pending)
            .Select(message => new ClaimedMessage
            {
                Id = message.Id,
                Type = message.Type,
                Payload = message.Payload,
                ExpiresAtUtc = message.ExpiresAtUtc,
                Attempts = message.Attempts,
                DueAtUtc = message.CreatedAtUtc,
                TraceParent = message.TraceParent,
            })
            .ToListAsync(cancellationToken);

        foreach (var message in messages)
        {
            await SendAsync(message, cancellationToken);
        }
    }

    /// <summary>
    /// Takes up to <paramref name="batchSize"/> messages that are due and sends them. Simultaneous senders take
    /// different messages (CON-008).
    /// </summary>
    /// <returns>How many messages it took.</returns>
    public async Task<int> SendDueAsync(int batchSize, CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var leaseEndUtc = nowUtc + Lease;

        // READPAST skips rows another sender is taking; the same statement gives the taken ones a lease, and returns
        // when each was due.
        var claimed = await db.Database.SqlQuery<ClaimedMessage>(
            $"""
            WITH due AS (
                SELECT TOP ({batchSize}) Id, Type, Payload, ExpiresAtUtc, Attempts, NextAttemptAtUtc, TraceParent
                FROM dbo.OutboxMessages WITH (ROWLOCK, UPDLOCK, READPAST)
                WHERE Status = N'Pending' AND NextAttemptAtUtc <= {nowUtc}
                ORDER BY NextAttemptAtUtc)
            UPDATE due SET NextAttemptAtUtc = {leaseEndUtc}
            OUTPUT inserted.Id, inserted.Type, inserted.Payload, inserted.ExpiresAtUtc, inserted.Attempts,
                deleted.NextAttemptAtUtc AS DueAtUtc, inserted.TraceParent
            """).ToListAsync(cancellationToken);

        foreach (var message in claimed)
        {
            await SendAsync(message, cancellationToken);
        }

        return claimed.Count;
    }

    /// <summary>Deletes messages sent or abandoned before <paramref name="beforeUtc"/>.</summary>
    public Task<int> DeleteProcessedAsync(DateTime beforeUtc, CancellationToken cancellationToken) =>
        db.OutboxMessages
            .Where(message => message.Status != OutboxMessageStatus.Pending && message.ProcessedAtUtc < beforeUtc)
            .ExecuteDeleteAsync(cancellationToken);

    private async Task SendAsync(ClaimedMessage message, CancellationToken cancellationToken)
    {
        using var activity = StartActivity(message);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        metrics.RecordOutboxLag(message.Type, nowUtc - message.DueAtUtc);
        if (nowUtc >= message.ExpiresAtUtc)
        {
            await AbandonAsync(message, message.Attempts, "It expired before it could be sent.", activity);
            return;
        }

        var attempts = message.Attempts + 1;
        activity?.SetTag(RendivoTelemetry.Attributes.OutboxAttempt, attempts);
        try
        {
            await DeliverAsync(message, cancellationToken);
        }
        catch (Exception exception) when (exception is UnreadableMessageException or CryptographicException or JsonException)
        {
            activity?.SetTag(RendivoTelemetry.Attributes.ErrorType, exception.GetType().FullName);
            await AbandonAsync(message, attempts, $"It can't be read: {exception.Message}", activity);
            return;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            activity?.SetTag(RendivoTelemetry.Attributes.ErrorType, exception.GetType().FullName);
            var nextAttemptAtUtc = timeProvider.GetUtcNow().UtcDateTime + RetryDelay(attempts);
            if (nextAttemptAtUtc >= message.ExpiresAtUtc)
            {
                await AbandonAsync(
                    message, attempts, $"It expires before it could be retried. The last attempt failed: {exception.Message}", activity);
                return;
            }

            LogRetrying(exception, message.Type, message.Id, attempts, nextAttemptAtUtc);
            Record(activity, message, Failed);
            await db.OutboxMessages
                .Where(row => row.Id == message.Id && row.Status == OutboxMessageStatus.Pending)
                .ExecuteUpdateAsync(
                    row => row
                        .SetProperty(m => m.Attempts, attempts)
                        .SetProperty(m => m.NextAttemptAtUtc, nextAttemptAtUtc)
                        .SetProperty(m => m.LastError, Truncate(exception.Message)),
                    CancellationToken.None);
            return;
        }

        // Recorded even if the host is stopping: the message has gone, so it mustn't be sent again.
        await db.OutboxMessages
            .Where(row => row.Id == message.Id && row.Status == OutboxMessageStatus.Pending)
            .ExecuteUpdateAsync(
                row => row
                    .SetProperty(m => m.Status, OutboxMessageStatus.Sent)
                    .SetProperty(m => m.ProcessedAtUtc, timeProvider.GetUtcNow().UtcDateTime)
                    .SetProperty(m => m.Attempts, attempts)
                    .SetProperty(m => m.Payload, (byte[]?)null)
                    .SetProperty(m => m.LastError, (string?)null),
                CancellationToken.None);
        Record(activity, message, Sent);
    }

    /// <summary>
    /// A span for one attempt. Sent by the request that saved it, it's part of the request's trace; sent later by the
    /// background sender, it starts a trace of its own, linked to the one that saved it (OBS-002).
    /// </summary>
    private static Activity? StartActivity(ClaimedMessage message)
    {
        ActivityLink[]? links = null;
        if (Activity.Current is null && ActivityContext.TryParse(message.TraceParent, null, isRemote: true, out var saved))
        {
            links = [new ActivityLink(saved)];
        }

        var activity = RendivoTelemetry.ActivitySource.StartActivity(
            $"outbox {message.Type}", ActivityKind.Consumer, parentContext: default, links: links);
        activity?.SetTag(RendivoTelemetry.Attributes.OutboxMessageId, message.Id);
        activity?.SetTag(RendivoTelemetry.Attributes.OutboxMessageType, message.Type);
        return activity;
    }

    private void Record(Activity? activity, ClaimedMessage message, string outcome)
    {
        activity?.SetTag(RendivoTelemetry.Attributes.OutboxOutcome, outcome);
        if (outcome != Sent)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
        }

        metrics.RecordOutboxMessage(message.Type, outcome);
    }

    private Task DeliverAsync(ClaimedMessage message, CancellationToken cancellationToken)
    {
        if (message.Payload is null)
        {
            throw new UnreadableMessageException("It has no payload.");
        }

        var json = protector.Unprotect(message.Id, message.Payload);
        if (DomainEventDispatcher.Handles(message.Type))
        {
            return domainEvents.DispatchAsync(message.Type, json, cancellationToken);
        }

        return message.Type switch
        {
            NotificationOutbox.VerificationCodeType => emails.SendVerificationCodeAsync(Read<VerificationCodeNotification>(json), cancellationToken),
            NotificationOutbox.BookingConfirmedType => emails.SendBookingConfirmedAsync(Read<BookingConfirmedNotification>(json), cancellationToken),
            NotificationOutbox.AppointmentReminderType => emails.SendAppointmentReminderAsync(Read<AppointmentReminderNotification>(json), cancellationToken),
            _ => throw new UnreadableMessageException($"Its type, {message.Type}, is unknown."),
        };
    }

    private async Task AbandonAsync(ClaimedMessage message, int attempts, string reason, Activity? activity)
    {
        LogAbandoned(message.Type, message.Id, attempts, reason);
        await db.OutboxMessages
            .Where(row => row.Id == message.Id && row.Status == OutboxMessageStatus.Pending)
            .ExecuteUpdateAsync(
                row => row
                    .SetProperty(m => m.Status, OutboxMessageStatus.Abandoned)
                    .SetProperty(m => m.ProcessedAtUtc, timeProvider.GetUtcNow().UtcDateTime)
                    .SetProperty(m => m.Attempts, attempts)
                    .SetProperty(m => m.Payload, (byte[]?)null)
                    .SetProperty(m => m.LastError, Truncate(reason)),
                CancellationToken.None);
        Record(activity, message, Abandoned);
    }

    /// <summary>The wait after the <paramref name="attempts"/>th failure: the retry delay, doubled each time, at most 15 minutes.</summary>
    private TimeSpan RetryDelay(int attempts)
    {
        var ticks = options.Value.RetryDelay.Ticks * Math.Pow(2, Math.Min(attempts - 1, 30));
        return ticks >= MaxRetryDelay.Ticks ? MaxRetryDelay : TimeSpan.FromTicks((long)ticks);
    }

    private static T Read<T>(byte[] json) =>
        JsonSerializer.Deserialize<T>(json) ?? throw new UnreadableMessageException("Its payload is empty.");

    private static string Truncate(string value) =>
        value.Length <= OutboxMessage.LastErrorMaxLength ? value : value[..OutboxMessage.LastErrorMaxLength];

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Couldn't send outbox message {Type} {Id} (attempt {Attempts}); retrying at {NextAttemptAtUtc:O}")]
    private partial void LogRetrying(Exception exception, string type, Guid id, int attempts, DateTime nextAttemptAtUtc);

    [LoggerMessage(Level = LogLevel.Error, Message = "Abandoned outbox message {Type} {Id} after {Attempts} attempt(s): {Reason}")]
    private partial void LogAbandoned(string type, Guid id, int attempts, string reason);

    /// <summary>A message, as a sender takes it.</summary>
    internal sealed class ClaimedMessage
    {
        public Guid Id { get; init; }

        public string Type { get; init; } = string.Empty;

        public byte[]? Payload { get; init; }

        public DateTime ExpiresAtUtc { get; init; }

        public int Attempts { get; init; }

        /// <summary>When it was due: when it was saved, or when its retry or schedule came due.</summary>
        public DateTime DueAtUtc { get; init; }

        public string? TraceParent { get; init; }
    }

    private sealed class UnreadableMessageException(string message) : Exception(message);
}
