namespace Rendivo.Domain.Tenants;

/// <summary>
/// A tenant's booking settings (docs/specification.md § 4). Durations are whole minutes.
/// </summary>
public sealed record BookingPolicy
{
    public static readonly TimeSpan MaxLeadTime = TimeSpan.FromDays(30);
    public static readonly TimeSpan MinBookingWindow = TimeSpan.FromDays(1);
    public static readonly TimeSpan MaxBookingWindow = TimeSpan.FromDays(365);
    public static readonly TimeSpan MaxCancellationDeadline = TimeSpan.FromDays(30);
    public const int MaxGuestBookingsPerDayLimit = 10;

    /// <exception cref="ArgumentOutOfRangeException">A value is outside the allowed range in § 4.</exception>
    public BookingPolicy(TimeSpan leadTime, TimeSpan bookingWindow, TimeSpan cancellationDeadline, int maxGuestBookingsPerDay)
    {
        EnsureWholeMinutesBetween(leadTime, TimeSpan.Zero, MaxLeadTime, nameof(leadTime));
        EnsureWholeMinutesBetween(bookingWindow, MinBookingWindow, MaxBookingWindow, nameof(bookingWindow));
        EnsureWholeMinutesBetween(cancellationDeadline, TimeSpan.Zero, MaxCancellationDeadline, nameof(cancellationDeadline));
        ArgumentOutOfRangeException.ThrowIfNegative(maxGuestBookingsPerDay);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxGuestBookingsPerDay, MaxGuestBookingsPerDayLimit);
        if (bookingWindow <= leadTime)
        {
            throw new ArgumentOutOfRangeException(nameof(bookingWindow), bookingWindow, "The booking window must be longer than the lead time.");
        }

        LeadTime = leadTime;
        BookingWindow = bookingWindow;
        CancellationDeadline = cancellationDeadline;
        MaxGuestBookingsPerDay = maxGuestBookingsPerDay;
    }

    /// <summary>The defaults in § 4: 2 hours lead time, 60 days ahead, 24 hours to cancel, 1 guest booking per day.</summary>
    public static BookingPolicy Default { get; } = new(TimeSpan.FromHours(2), TimeSpan.FromDays(60), TimeSpan.FromHours(24), 1);

    /// <summary>The minimum time between now and an appointment's start (BKG-005).</summary>
    public TimeSpan LeadTime { get; }

    /// <summary>The furthest ahead an appointment can start (BKG-006).</summary>
    public TimeSpan BookingWindow { get; }

    /// <summary>How long before the start a cancellation is still on time (BKG-010).</summary>
    public TimeSpan CancellationDeadline { get; }

    /// <summary>Active appointments a guest may hold per local date; 0 disables guest booking (GST-003, GST-004).</summary>
    public int MaxGuestBookingsPerDay { get; }

    private static void EnsureWholeMinutesBetween(TimeSpan value, TimeSpan min, TimeSpan max, string paramName)
    {
        if (value < min || value > max || value.Ticks % TimeSpan.TicksPerMinute != 0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, $"Must be whole minutes from {min} to {max}.");
        }
    }
}
