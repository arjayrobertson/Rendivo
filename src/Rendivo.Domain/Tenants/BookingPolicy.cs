using Rendivo.Domain.Common;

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
    public static readonly TimeSpan MinSlotInterval = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan MaxSlotInterval = TimeSpan.FromMinutes(120);
    public const int MaxGuestBookingsPerDayLimit = 10;

    /// <exception cref="ArgumentOutOfRangeException">A value is outside the allowed range in § 4.</exception>
    public BookingPolicy(
        TimeSpan leadTime,
        TimeSpan bookingWindow,
        TimeSpan cancellationDeadline,
        int maxGuestBookingsPerDay,
        TimeSpan slotInterval)
    {
        Durations.EnsureWholeMinutesBetween(leadTime, TimeSpan.Zero, MaxLeadTime, nameof(leadTime));
        Durations.EnsureWholeMinutesBetween(bookingWindow, MinBookingWindow, MaxBookingWindow, nameof(bookingWindow));
        Durations.EnsureWholeMinutesBetween(cancellationDeadline, TimeSpan.Zero, MaxCancellationDeadline, nameof(cancellationDeadline));
        Durations.EnsureWholeMinutesBetween(slotInterval, MinSlotInterval, MaxSlotInterval, nameof(slotInterval));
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
        SlotInterval = slotInterval;
    }

    /// <summary>
    /// The defaults in § 4: 2 hours lead time, 60 days ahead, 24 hours to cancel, 1 guest booking per day, and slots
    /// every 15 minutes.
    /// </summary>
    public static BookingPolicy Default { get; } =
        new(TimeSpan.FromHours(2), TimeSpan.FromDays(60), TimeSpan.FromHours(24), 1, TimeSpan.FromMinutes(15));

    /// <summary>The minimum time between now and an appointment's start (BKG-005).</summary>
    public TimeSpan LeadTime { get; }

    /// <summary>The furthest ahead an appointment can start (BKG-006).</summary>
    public TimeSpan BookingWindow { get; }

    /// <summary>How long before the start a cancellation is still on time (BKG-010).</summary>
    public TimeSpan CancellationDeadline { get; }

    /// <summary>Active appointments a guest may hold per local date; 0 disables guest booking (GST-003, GST-004).</summary>
    public int MaxGuestBookingsPerDay { get; }

    /// <summary>The spacing of slot starts from the start of each working-hours range (AVL-004).</summary>
    public TimeSpan SlotInterval { get; }
}
