using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;

namespace Rendivo.Domain.Scheduling;

/// <summary>A period a staff member is busy, as UTC instants <c>[StartUtc, EndUtc)</c>.</summary>
public sealed record BusyPeriod(DateTime StartUtc, DateTime EndUtc)
{
    public bool Overlaps(DateTime startUtc, DateTime endUtc) => StartUtc < endUtc && startUtc < EndUtc;
}

/// <summary>A start time at which a service can be booked with a staff member, and when the service would end.</summary>
public sealed record AvailableSlot(DateTime StartUtc, DateTime EndUtc);

/// <summary>Everything that decides one staff member's slots for one service on one local date (AVL-001).</summary>
/// <param name="Date">The date in the tenant's time zone.</param>
/// <param name="WorkingHours">The staff member's weekly hours, in the tenant's local time.</param>
/// <param name="Busy">Schedule exceptions and, from 1D, active appointments, including their buffers.</param>
public sealed record SlotSearch(
    DateOnly Date,
    TimeZoneInfo TimeZone,
    IReadOnlyCollection<WorkingHoursRange> WorkingHours,
    TimeSpan Duration,
    TimeSpan Buffer,
    BookingPolicy Policy,
    IReadOnlyCollection<BusyPeriod> Busy,
    DateTime NowUtc);

/// <summary>Computes available slots. A pure function: everything it depends on is in the <see cref="SlotSearch"/>.</summary>
public static class Availability
{
    /// <summary>
    /// The slots, earliest first. Slot starts step by the slot interval from each working-hours range's start, in local
    /// time (AVL-004). A slot is offered only if:
    /// the service fits inside the range, while its buffer may run past the end (AVL-002);
    /// the service and buffer overlap nothing busy (AVL-003);
    /// it starts at least the lead time from now and at most the booking window from now (AVL-005);
    /// and its local start exists. A local time that happens twice is offered once, at its first occurrence (TIME-003).
    /// </summary>
    public static IReadOnlyList<AvailableSlot> FindSlots(SlotSearch search)
    {
        var earliestStartUtc = search.NowUtc + search.Policy.LeadTime;
        var latestStartUtc = search.NowUtc + search.Policy.BookingWindow;
        var interval = search.Policy.SlotInterval;
        var slots = new List<AvailableSlot>();

        foreach (var range in search.WorkingHours.Where(range => range.Day == search.Date.DayOfWeek).OrderBy(range => range.Start))
        {
            var rangeEndUtc = LocalTime.BoundaryToUtc(search.Date.ToDateTime(range.End), search.TimeZone);

            for (var start = range.Start.ToTimeSpan(); start < range.End.ToTimeSpan(); start += interval)
            {
                var startUtc = LocalTime.ToUtc(search.Date.ToDateTime(TimeOnly.FromTimeSpan(start)), search.TimeZone);
                if (startUtc is not { } slotStartUtc)
                {
                    continue; // Skipped by a daylight saving change.
                }

                var endUtc = slotStartUtc + search.Duration;
                var blockedUntilUtc = endUtc + search.Buffer;
                var available = endUtc <= rangeEndUtc
                    && slotStartUtc >= earliestStartUtc
                    && slotStartUtc <= latestStartUtc
                    && !search.Busy.Any(busy => busy.Overlaps(slotStartUtc, blockedUntilUtc));

                if (available)
                {
                    slots.Add(new AvailableSlot(slotStartUtc, endUtc));
                }
            }
        }

        return [.. slots.OrderBy(slot => slot.StartUtc)];
    }
}
