using Rendivo.Domain.Scheduling;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Scheduling;

/// <summary>One service with one staff member on one local date of a tenant: what availability is cached for.</summary>
public sealed record AvailabilityKey(Guid TenantId, Guid ServiceId, Guid StaffMemberId, DateOnly Date);

/// <summary>
/// What availability reads from the database for an <see cref="AvailabilityKey"/> (AVL-008): either why there are no
/// slots, such as an inactive service, or what decides them. Slots are worked out from it on every request, so lead
/// time, the booking window, and pending bookings that expire stay exact while it's cached.
/// </summary>
/// <param name="ErrorCode">The code of the error to return instead of slots, such as <c>Booking.ServiceNotOffered</c>.</param>
public sealed record AvailabilitySnapshot(string? ErrorCode, AvailabilityInputs? Inputs)
{
    public static AvailabilitySnapshot Failed(Domain.Common.Error error) => new(error.Code, null);
}

/// <param name="Busy">Time off and active appointments around the date, appointments until their buffer ends.</param>
public sealed record AvailabilityInputs(
    string TimeZoneId,
    TimeSpan LeadTime,
    TimeSpan BookingWindow,
    TimeSpan CancellationDeadline,
    int MaxGuestBookingsPerDay,
    TimeSpan SlotInterval,
    TimeSpan Duration,
    TimeSpan Buffer,
    IReadOnlyList<CachedWorkingHours> WorkingHours,
    IReadOnlyList<CachedBusyPeriod> Busy)
{
    /// <summary>The slots on <paramref name="date"/> as of <paramref name="nowUtc"/>, however long ago this was read.</summary>
    public IReadOnlyList<AvailableSlot> FindSlots(DateOnly date, DateTime nowUtc) =>
        Availability.FindSlots(new SlotSearch(
            date,
            TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId),
            [.. WorkingHours.Select(hours => new WorkingHoursRange(hours.Day, hours.Start, hours.End))],
            Duration,
            Buffer,
            new BookingPolicy(LeadTime, BookingWindow, CancellationDeadline, MaxGuestBookingsPerDay, SlotInterval),

            // A pending booking stops holding its time when it expires, cached or not (GST-009).
            [.. Busy
                .Where(period => period.ActiveUntilUtc is null || period.ActiveUntilUtc > nowUtc)
                .Select(period => new BusyPeriod(period.StartUtc, period.EndUtc))],
            nowUtc));
}

public sealed record CachedWorkingHours(DayOfWeek Day, TimeOnly Start, TimeOnly End);

/// <param name="ActiveUntilUtc">When a pending booking stops holding its time (GST-009); none for time off and confirmed bookings.</param>
public sealed record CachedBusyPeriod(DateTime StartUtc, DateTime EndUtc, DateTime? ActiveUntilUtc);

/// <summary>
/// Keeps availability snapshots for a short while (AVL-008). Saving a change to what a snapshot was read from, such
/// as a booking or the staff member's hours, clears it once the change is committed.
/// </summary>
public interface IAvailabilityCache
{
    /// <summary>The cached snapshot for <paramref name="key"/>, or the one <paramref name="load"/> reads, which is then cached.</summary>
    ValueTask<AvailabilitySnapshot> GetOrLoadAsync(
        AvailabilityKey key,
        Func<CancellationToken, Task<AvailabilitySnapshot>> load,
        CancellationToken cancellationToken);
}
