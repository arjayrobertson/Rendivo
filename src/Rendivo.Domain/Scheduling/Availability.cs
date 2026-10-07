using Rendivo.Domain.Booking;
using Rendivo.Domain.Common;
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
/// <param name="Busy">Schedule exceptions and active appointments, including their buffers.</param>
public sealed record SlotSearch(
    DateOnly Date,
    TimeZoneInfo TimeZone,
    IReadOnlyCollection<WorkingHoursRange> WorkingHours,
    TimeSpan Duration,
    TimeSpan Buffer,
    BookingPolicy Policy,
    IReadOnlyCollection<BusyPeriod> Busy,
    DateTime NowUtc);

/// <summary>Everything that decides whether one start time can be booked (BKG-001–BKG-007).</summary>
/// <param name="TimeOff">The staff member's schedule exceptions around the start.</param>
/// <param name="Appointments">Other active appointments of the staff member around the start, as <c>[StartUtc, BlockedUntilUtc)</c>.</param>
public sealed record BookingCheck(
    DateTime StartUtc,
    TimeZoneInfo TimeZone,
    IReadOnlyCollection<WorkingHoursRange> WorkingHours,
    TimeSpan Duration,
    TimeSpan Buffer,
    BookingPolicy Policy,
    IReadOnlyCollection<BusyPeriod> TimeOff,
    IReadOnlyCollection<BusyPeriod> Appointments,
    DateTime NowUtc);

/// <summary>Computes available slots and checks bookings. Pure functions: everything they use is passed in.</summary>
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

        return
        [
            .. CandidateSlots(search.Date, search.TimeZone, search.WorkingHours, search.Duration, search.Policy.SlotInterval)
                .Where(slot => slot.StartUtc >= earliestStartUtc
                    && slot.StartUtc <= latestStartUtc
                    && !search.Busy.Any(busy => busy.Overlaps(slot.StartUtc, slot.EndUtc + search.Buffer))),
        ];
    }

    /// <summary>
    /// Whether a start can be booked, or the first rule it breaks: the lead time (BKG-005), the booking window
    /// (BKG-006), working hours (BKG-001), the slot grid (BKG-007), time off (BKG-003), and other active appointments
    /// (BKG-002), in that order.
    /// </summary>
    public static Error? CheckBooking(BookingCheck check)
    {
        var endUtc = check.StartUtc + check.Duration;
        var blockedUntilUtc = endUtc + check.Buffer;

        if (check.StartUtc < check.NowUtc + check.Policy.LeadTime)
        {
            return BookingErrors.LeadTimeNotMet(check.Policy.LeadTime);
        }

        if (check.StartUtc > check.NowUtc + check.Policy.BookingWindow)
        {
            return BookingErrors.OutsideBookingWindow(check.Policy.BookingWindow);
        }

        var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(check.StartUtc, check.TimeZone));
        var candidates = CandidateSlots(localDate, check.TimeZone, check.WorkingHours, check.Duration, check.Policy.SlotInterval);
        if (!candidates.Any(slot => slot.StartUtc == check.StartUtc))
        {
            var withinHours = RangesOn(localDate, check.TimeZone, check.WorkingHours)
                .Any(range => range.StartUtc <= check.StartUtc && endUtc <= range.EndUtc);
            return withinHours ? BookingErrors.InvalidSlot : BookingErrors.OutsideWorkingHours;
        }

        if (check.TimeOff.Any(timeOff => timeOff.Overlaps(check.StartUtc, blockedUntilUtc)))
        {
            return BookingErrors.StaffUnavailable;
        }

        if (check.Appointments.Any(appointment => appointment.Overlaps(check.StartUtc, blockedUntilUtc)))
        {
            return BookingErrors.SlotUnavailable;
        }

        return null;
    }

    // Every start on the slot grid whose service fits its range, ignoring the clock and anything busy.
    private static IEnumerable<AvailableSlot> CandidateSlots(
        DateOnly date,
        TimeZoneInfo timeZone,
        IEnumerable<WorkingHoursRange> workingHours,
        TimeSpan duration,
        TimeSpan interval)
    {
        foreach (var range in workingHours.Where(range => range.Day == date.DayOfWeek).OrderBy(range => range.Start))
        {
            var rangeEndUtc = LocalTime.BoundaryToUtc(date.ToDateTime(range.End), timeZone);

            for (var start = range.Start.ToTimeSpan(); start < range.End.ToTimeSpan(); start += interval)
            {
                if (LocalTime.ToUtc(date.ToDateTime(TimeOnly.FromTimeSpan(start)), timeZone) is not { } startUtc)
                {
                    continue; // Skipped by a daylight saving change.
                }

                if (startUtc + duration <= rangeEndUtc)
                {
                    yield return new AvailableSlot(startUtc, startUtc + duration);
                }
            }
        }
    }

    private static IEnumerable<BusyPeriod> RangesOn(DateOnly date, TimeZoneInfo timeZone, IEnumerable<WorkingHoursRange> workingHours) =>
        workingHours
            .Where(range => range.Day == date.DayOfWeek)
            .Select(range => new BusyPeriod(
                LocalTime.BoundaryToUtc(date.ToDateTime(range.Start), timeZone),
                LocalTime.BoundaryToUtc(date.ToDateTime(range.End), timeZone)));
}
