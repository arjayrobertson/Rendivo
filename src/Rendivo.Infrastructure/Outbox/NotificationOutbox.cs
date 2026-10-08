using Rendivo.Application.Abstractions.Notifications;
using Rendivo.Infrastructure.Database;

namespace Rendivo.Infrastructure.Outbox;

/// <summary>
/// Adds notifications to the outbox in the request's database context, so they're saved with the change they report
/// (NTF-003).
/// </summary>
internal sealed class NotificationOutbox(RendivoDbContext db, OutboxWriter writer, TimeProvider timeProvider) : INotificationOutbox
{
    public const string VerificationCodeType = "Notification.VerificationCode";
    public const string BookingConfirmedType = "Notification.BookingConfirmed";
    public const string AppointmentReminderType = "Notification.AppointmentReminder";

    /// <summary>How long a confirmation email is retried, at most; never past the booking's start.</summary>
    public static readonly TimeSpan ConfirmationRetryLimit = TimeSpan.FromHours(24);

    // A code is no use once it expires (GST-008).
    public void Add(VerificationCodeNotification notification) =>
        db.OutboxMessages.Add(writer.Create(VerificationCodeType, notification, notification.ExpiresAtUtc));

    public void Add(BookingConfirmedNotification notification)
    {
        var limitUtc = timeProvider.GetUtcNow().UtcDateTime + ConfirmationRetryLimit;
        db.OutboxMessages.Add(writer.Create(
            BookingConfirmedType, notification, notification.Booking.StartUtc < limitUtc ? notification.Booking.StartUtc : limitUtc));
    }

    // No use once the appointment starts.
    public void Add(AppointmentReminderNotification notification) =>
        db.OutboxMessages.Add(writer.Create(AppointmentReminderType, notification, notification.Booking.StartUtc));
}
