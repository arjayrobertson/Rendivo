using Rendivo.Domain.Scheduling;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;

namespace Rendivo.Domain.UnitTests.Scheduling;

[Trait("Feature", "F-040")]
public class AvailabilityTests
{
    /// <summary>UTC+8 all year, like Asia/Manila.</summary>
    private static readonly TimeZoneInfo PlusEight = TestTimeZones.Fixed("Test/PlusEight", hours: 8);

    /// <summary>2026-10-19 is a Monday.</summary>
    private static readonly DateOnly Monday = new(2026, 10, 19);

    /// <summary>A "now" well before <see cref="Monday"/>, so the lead time and booking window don't interfere.</summary>
    private static readonly DateTime LongBefore = Utc(2026, 10, 1, 0, 0);

    [Fact]
    [Trait("Rule", "AVL-004")]
    [Trait("Rule", "AVL-006")]
    public void Slots_start_every_interval_from_the_start_of_the_range()
    {
        var slots = Availability.FindSlots(Search(Monday, PlusEight, [Hours(DayOfWeek.Monday, 9, 0, 12, 0)], durationMinutes: 60, intervalMinutes: 30));

        // 09:00–11:00 local is 01:00–03:00 UTC; 11:30 would end after 12:00.
        slots.Select(slot => slot.StartUtc).ShouldBe(
        [
            Utc(2026, 10, 19, 1, 0), Utc(2026, 10, 19, 1, 30), Utc(2026, 10, 19, 2, 0), Utc(2026, 10, 19, 2, 30), Utc(2026, 10, 19, 3, 0),
        ]);
        slots.ShouldAllBe(slot => slot.StartUtc.Kind == DateTimeKind.Utc && slot.EndUtc == slot.StartUtc.AddMinutes(60));
    }

    [Fact]
    [Trait("Rule", "AVL-002")]
    public void The_service_must_fit_inside_one_range()
    {
        var slots = Availability.FindSlots(Search(
            Monday,
            PlusEight,
            [Hours(DayOfWeek.Monday, 9, 0, 12, 0), Hours(DayOfWeek.Monday, 13, 0, 15, 0)],
            durationMinutes: 90,
            intervalMinutes: 30));

        LocalStarts(slots, PlusEight).ShouldBe(["09:00", "09:30", "10:00", "10:30", "13:00", "13:30"]);
    }

    [Fact]
    [Trait("Rule", "AVL-002")]
    public void The_buffer_may_run_past_the_end_of_working_hours()
    {
        var slots = Availability.FindSlots(Search(
            Monday, PlusEight, [Hours(DayOfWeek.Monday, 9, 0, 10, 0)], durationMinutes: 60, bufferMinutes: 30));

        LocalStarts(slots, PlusEight).ShouldBe(["09:00"]);
    }

    [Fact]
    [Trait("Rule", "AVL-003")]
    public void Busy_periods_block_slots_together_with_their_buffer()
    {
        var busy = new BusyPeriod(Local(Monday, 10, 30, PlusEight), Local(Monday, 11, 0, PlusEight));

        var slots = Availability.FindSlots(Search(
            Monday, PlusEight, [Hours(DayOfWeek.Monday, 9, 0, 12, 0)], durationMinutes: 30, bufferMinutes: 15, intervalMinutes: 30, busy: [busy]));

        // 10:00 would be blocked until 10:45; 11:00 starts as the busy period ends.
        LocalStarts(slots, PlusEight).ShouldBe(["09:00", "09:30", "11:00", "11:30"]);
    }

    [Fact]
    [Trait("Rule", "SCH-004")]
    public void Time_off_spanning_several_days_blocks_every_slot_in_it()
    {
        var timeOff = new BusyPeriod(Local(Monday.AddDays(-1), 0, 0, PlusEight), Local(Monday.AddDays(2), 0, 0, PlusEight));

        var slots = Availability.FindSlots(Search(Monday, PlusEight, [Hours(DayOfWeek.Monday, 9, 0, 17, 0)], busy: [timeOff]));

        slots.ShouldBeEmpty();
    }

    [Fact]
    [Trait("Rule", "AVL-005")]
    public void Slots_sooner_than_the_lead_time_are_not_offered()
    {
        var now = Local(Monday, 7, 30, PlusEight);

        var slots = Availability.FindSlots(Search(
            Monday, PlusEight, [Hours(DayOfWeek.Monday, 9, 0, 12, 0)], durationMinutes: 30, intervalMinutes: 30, nowUtc: now, leadTime: TimeSpan.FromHours(2)));

        LocalStarts(slots, PlusEight).First().ShouldBe("09:30");
    }

    [Fact]
    [Trait("Rule", "AVL-005")]
    public void Slots_later_than_the_booking_window_are_not_offered()
    {
        var now = Local(Monday, 10, 0, PlusEight).AddDays(-1);

        var slots = Availability.FindSlots(Search(
            Monday, PlusEight, [Hours(DayOfWeek.Monday, 9, 0, 12, 0)], durationMinutes: 30, intervalMinutes: 30, nowUtc: now, leadTime: TimeSpan.Zero, bookingWindow: TimeSpan.FromDays(1)));

        LocalStarts(slots, PlusEight).ShouldBe(["09:00", "09:30", "10:00"]);
    }

    [Fact]
    [Trait("Rule", "TIME-002")]
    public void Working_hours_and_the_day_are_the_tenants_local_ones()
    {
        var minusFive = TestTimeZones.Fixed("Test/MinusFive", hours: -5);

        var slots = Availability.FindSlots(Search(Monday, minusFive, [Hours(DayOfWeek.Monday, 20, 0, 21, 0)], durationMinutes: 60));

        // 20:00 on Monday at UTC-5 is 01:00 on Tuesday in UTC: the local day decides.
        slots.ShouldHaveSingleItem().StartUtc.ShouldBe(Utc(2026, 10, 20, 1, 0));
    }

    [Fact]
    public void Days_without_working_hours_have_no_slots()
    {
        Availability.FindSlots(Search(Monday, PlusEight, [Hours(DayOfWeek.Tuesday, 9, 0, 17, 0)])).ShouldBeEmpty();
        Availability.FindSlots(Search(Monday, PlusEight, [])).ShouldBeEmpty();
    }

    [Fact]
    [Trait("Rule", "TIME-003")]
    public void Local_times_the_clocks_skip_are_not_offered()
    {
        // On 2027-03-14 the clocks go from 02:00 to 03:00.
        var sunday = new DateOnly(2027, 3, 14);

        var slots = Availability.FindSlots(Search(
            sunday,
            TestTimeZones.UsEastern,
            [Hours(DayOfWeek.Sunday, 1, 0, 4, 0)],
            durationMinutes: 30,
            intervalMinutes: 30,
            nowUtc: Utc(2027, 3, 1, 0, 0)));

        // 01:00 and 01:30 at UTC-5, then 03:00 and 03:30 at UTC-4; 02:00 and 02:30 don't exist.
        slots.Select(slot => slot.StartUtc).ShouldBe(
            [Utc(2027, 3, 14, 6, 0), Utc(2027, 3, 14, 6, 30), Utc(2027, 3, 14, 7, 0), Utc(2027, 3, 14, 7, 30)]);
    }

    [Fact]
    [Trait("Rule", "TIME-003")]
    public void Local_times_that_happen_twice_are_offered_once_at_the_first_occurrence()
    {
        // On 2026-11-01 the clocks go back from 02:00 to 01:00, so 01:00–01:59 happens twice.
        var sunday = new DateOnly(2026, 11, 1);

        var slots = Availability.FindSlots(Search(
            sunday, TestTimeZones.UsEastern, [Hours(DayOfWeek.Sunday, 0, 0, 3, 0)], durationMinutes: 60, intervalMinutes: 60));

        // 00:00 and the first 01:00 at UTC-4, then 02:00 at UTC-5.
        slots.Select(slot => slot.StartUtc).ShouldBe([Utc(2026, 11, 1, 4, 0), Utc(2026, 11, 1, 5, 0), Utc(2026, 11, 1, 7, 0)]);
    }

    [Fact]
    [Trait("Rule", "TIME-003")]
    public void A_range_ending_in_skipped_time_ends_where_the_clocks_land()
    {
        var sunday = new DateOnly(2027, 3, 14);

        var slots = Availability.FindSlots(Search(
            sunday,
            TestTimeZones.UsEastern,
            [Hours(DayOfWeek.Sunday, 0, 0, 2, 30)],
            durationMinutes: 60,
            intervalMinutes: 60,
            nowUtc: Utc(2027, 3, 1, 0, 0)));

        // The range ends at 02:30, which doesn't exist: in elapsed time it ends at 03:00 UTC-4, two hours after 00:00 UTC-5.
        slots.Select(slot => slot.StartUtc).ShouldBe([Utc(2027, 3, 14, 5, 0), Utc(2027, 3, 14, 6, 0)]);
    }

    private static SlotSearch Search(
        DateOnly date,
        TimeZoneInfo timeZone,
        WorkingHoursRange[] hours,
        int durationMinutes = 60,
        int bufferMinutes = 0,
        int intervalMinutes = 30,
        BusyPeriod[]? busy = null,
        DateTime? nowUtc = null,
        TimeSpan? leadTime = null,
        TimeSpan? bookingWindow = null) =>
        new(
            date,
            timeZone,
            hours,
            TimeSpan.FromMinutes(durationMinutes),
            TimeSpan.FromMinutes(bufferMinutes),
            new BookingPolicy(leadTime ?? TimeSpan.FromHours(2), bookingWindow ?? TimeSpan.FromDays(60), TimeSpan.FromHours(24), 1, TimeSpan.FromMinutes(intervalMinutes)),
            busy ?? [],
            nowUtc ?? LongBefore);

    private static WorkingHoursRange Hours(DayOfWeek day, int startHour, int startMinute, int endHour, int endMinute) =>
        new(day, new TimeOnly(startHour, startMinute), new TimeOnly(endHour, endMinute));

    private static DateTime Utc(int year, int month, int day, int hour, int minute) =>
        new(year, month, day, hour, minute, 0, DateTimeKind.Utc);

    private static DateTime Local(DateOnly date, int hour, int minute, TimeZoneInfo timeZone) =>
        LocalTime.ToUtc(date.ToDateTime(new TimeOnly(hour, minute)), timeZone)!.Value;

    private static string[] LocalStarts(IEnumerable<AvailableSlot> slots, TimeZoneInfo timeZone) =>
        [.. slots.Select(slot => TimeZoneInfo.ConvertTimeFromUtc(slot.StartUtc, timeZone).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture))];
}

[Trait("Rule", "TIME-003")]
public class LocalTimeTests
{
    [Fact]
    public void A_skipped_local_time_has_no_instant()
    {
        LocalTime.ToUtc(new DateTime(2027, 3, 14, 2, 30, 0), TestTimeZones.UsEastern).ShouldBeNull();
    }

    [Fact]
    public void A_local_time_that_happens_twice_gives_its_first_occurrence()
    {
        LocalTime.ToUtc(new DateTime(2026, 11, 1, 1, 30, 0), TestTimeZones.UsEastern)
            .ShouldBe(new DateTime(2026, 11, 1, 5, 30, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void A_boundary_in_skipped_time_falls_where_the_clocks_land()
    {
        LocalTime.BoundaryToUtc(new DateTime(2027, 3, 14, 2, 30, 0), TestTimeZones.UsEastern)
            .ShouldBe(new DateTime(2027, 3, 14, 7, 0, 0, DateTimeKind.Utc));
    }
}

/// <summary>Time zones with fixed rules, so tests don't depend on the operating system's time zone data.</summary>
internal static class TestTimeZones
{
    /// <summary>UTC-5, with daylight saving (UTC-4) from the second Sunday of March to the first Sunday of November, at 02:00.</summary>
    public static readonly TimeZoneInfo UsEastern = TimeZoneInfo.CreateCustomTimeZone(
        "Test/UsEastern",
        TimeSpan.FromHours(-5),
        "Test US Eastern",
        "Test US Eastern Standard",
        "Test US Eastern Daylight",
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue.Date,
                DateTime.MaxValue.Date,
                TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday)),
        ]);

    public static TimeZoneInfo Fixed(string id, int hours) =>
        TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromHours(hours), id, id);
}
