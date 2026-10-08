namespace Rendivo.Application.Abstractions.Notifications;

/// <summary>The business a notification comes from.</summary>
public sealed record BusinessDetails(string Name, string Slug, string TimeZoneId);

/// <summary>What was booked, as the customer sees it.</summary>
/// <param name="Price">In PHP, as it was when booked.</param>
public sealed record BookingDetails(Guid AppointmentId, string ServiceName, string StaffName, DateTime StartUtc, DateTime EndUtc, decimal Price);

/// <summary>A one-time code (NTF-001): for a pending booking when <paramref name="Booking"/> is set, otherwise for an account.</summary>
public sealed record VerificationCodeNotification(
    string To,
    string Name,
    BusinessDetails Business,
    string Code,
    DateTime ExpiresAtUtc,
    BookingDetails? Booking);

/// <summary>A confirmed booking, with the secret for the customer's manage link (NTF-004, GST-012).</summary>
public sealed record BookingConfirmedNotification(
    string To,
    string Name,
    BusinessDetails Business,
    BookingDetails Booking,
    string ManageToken);

/// <summary>
/// Tells customers about their bookings through the outbox (NTF-003). A notification added here is saved by the unit
/// of work's next save, in the same transaction as the change it reports, so it exists exactly when the change does.
/// Once the command finishes, what it saved is sent; a failed send is retried in the background, and never fails or
/// undoes the request (NTF-005).
/// </summary>
public interface INotificationOutbox
{
    void Add(VerificationCodeNotification notification);

    void Add(BookingConfirmedNotification notification);

    /// <summary>
    /// Sends the notifications added in this scope that were saved, without waiting for the background sender. The
    /// dispatcher calls it after each command.
    /// </summary>
    Task SendSavedAsync(CancellationToken cancellationToken);
}
