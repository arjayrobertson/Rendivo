using System.Text.Json;
using Microsoft.Extensions.Logging;
using Rendivo.Application.Abstractions.Notifications;
using Rendivo.Infrastructure.Database;

namespace Rendivo.Infrastructure.Outbox;

/// <summary>
/// Adds notifications to the outbox in the request's database context, so they're saved with the change they report
/// (NTF-003), and sends the saved ones when the command finishes.
/// </summary>
internal sealed partial class NotificationOutbox(
    RendivoDbContext db,
    OutboxPayloadProtector protector,
    OutboxSender sender,
    TimeProvider timeProvider,
    ILogger<NotificationOutbox> logger) : INotificationOutbox
{
    public const string VerificationCodeType = "Notification.VerificationCode";
    public const string BookingConfirmedType = "Notification.BookingConfirmed";

    /// <summary>How long a confirmation email is retried, at most; never past the booking's start.</summary>
    public static readonly TimeSpan ConfirmationRetryLimit = TimeSpan.FromHours(24);

    private readonly List<Guid> _added = [];

    // A code is no use once it expires (GST-008).
    public void Add(VerificationCodeNotification notification) =>
        Add(VerificationCodeType, notification, notification.ExpiresAtUtc);

    public void Add(BookingConfirmedNotification notification)
    {
        var limitUtc = timeProvider.GetUtcNow().UtcDateTime + ConfirmationRetryLimit;
        Add(BookingConfirmedType, notification, notification.Booking.StartUtc < limitUtc ? notification.Booking.StartUtc : limitUtc);
    }

    public async Task SendSavedAsync(CancellationToken cancellationToken)
    {
        if (_added.Count == 0)
        {
            return;
        }

        // Messages that weren't saved, or whose transaction rolled back, aren't in the database and aren't sent.
        Guid[] added = [.. _added];
        _added.Clear();
        try
        {
            await sender.SendAsync(added, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The change is saved, so the request succeeds (NTF-005); the background sender takes the messages when
            // their lease ends.
            LogNotSent(exception, added.Length);
        }
    }

    private void Add<TNotification>(string type, TNotification notification, DateTime expiresAtUtc)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var id = Guid.CreateVersion7();
        db.OutboxMessages.Add(new OutboxMessage
        {
            Id = id,
            Type = type,
            Payload = protector.Protect(id, JsonSerializer.SerializeToUtf8Bytes(notification)),
            CreatedAtUtc = nowUtc,

            // This request sends it once it's saved; the background sender takes it only if that doesn't happen.
            NextAttemptAtUtc = nowUtc + OutboxSender.Lease,
            ExpiresAtUtc = expiresAtUtc,
            Status = OutboxMessageStatus.Pending,
        });
        _added.Add(id);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Couldn't send {Count} saved outbox message(s); the background sender will")]
    private partial void LogNotSent(Exception exception, int count);
}
