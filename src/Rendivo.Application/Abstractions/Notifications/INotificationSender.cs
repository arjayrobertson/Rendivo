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
/// Tells customers about their bookings. Send after the change it reports is saved: a failed delivery is logged, not
/// thrown, and the customer can ask for a new code (NTF-005).
/// </summary>
public interface INotificationSender
{
    Task SendVerificationCodeAsync(VerificationCodeNotification notification, CancellationToken cancellationToken);

    Task SendBookingConfirmedAsync(BookingConfirmedNotification notification, CancellationToken cancellationToken);
}
