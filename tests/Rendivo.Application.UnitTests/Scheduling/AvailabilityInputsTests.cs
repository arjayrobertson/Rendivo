using Rendivo.Application.Scheduling;

namespace Rendivo.Application.UnitTests.Scheduling;

/// <summary>Slots are worked out from cached inputs as of the time they're asked for (AVL-008).</summary>
public class AvailabilityInputsTests
{
    // A Tuesday. 09:00–12:00 in Manila is 01:00–04:00 UTC.
    private static readonly DateOnly Date = new(2026, 10, 20);
    private static readonly DateTime ReadAtUtc = new(2026, 10, 19, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    [Trait("Rule", "AVL-008")]
    [Trait("Rule", "GST-009")]
    public void A_pending_booking_stops_holding_its_time_when_it_expires_while_cached()
    {
        var inputs = Inputs(new CachedBusyPeriod(At(1), At(2), ActiveUntilUtc: ReadAtUtc.AddMinutes(15)));

        Starts(inputs.FindSlots(Date, ReadAtUtc)).ShouldBe([At(2), At(3)]);
        Starts(inputs.FindSlots(Date, ReadAtUtc.AddMinutes(16))).ShouldBe([At(1), At(2), At(3)]);
    }

    [Fact]
    [Trait("Rule", "AVL-008")]
    public void Confirmed_bookings_and_time_off_hold_their_time_however_long_they_are_cached()
    {
        var inputs = Inputs(
            new CachedBusyPeriod(At(1), At(2), ActiveUntilUtc: null),
            new CachedBusyPeriod(At(3), At(4), ActiveUntilUtc: null));

        Starts(inputs.FindSlots(Date, ReadAtUtc.AddDays(1).AddHours(-12))).ShouldBe([At(2)]);
    }

    [Fact]
    [Trait("Rule", "AVL-008")]
    [Trait("Rule", "AVL-005")]
    public void The_lead_time_counts_from_when_slots_are_asked_for_not_when_they_were_read()
    {
        var inputs = Inputs() with { LeadTime = TimeSpan.FromHours(2) };

        // 2 hours' lead time: at 23:30 UTC on the day before, 01:00 is too soon and 02:00 isn't.
        Starts(inputs.FindSlots(Date, ReadAtUtc)).ShouldBe([At(1), At(2), At(3)]);
        Starts(inputs.FindSlots(Date, At(0).AddMinutes(-30))).ShouldBe([At(2), At(3)]);
    }

    private static AvailabilityInputs Inputs(params CachedBusyPeriod[] busy) => new(
        "Asia/Manila",
        LeadTime: TimeSpan.Zero,
        BookingWindow: TimeSpan.FromDays(60),
        CancellationDeadline: TimeSpan.FromHours(24),
        MaxGuestBookingsPerDay: 1,
        SlotInterval: TimeSpan.FromMinutes(60),
        Duration: TimeSpan.FromMinutes(60),
        Buffer: TimeSpan.Zero,
        [new CachedWorkingHours(DayOfWeek.Tuesday, new TimeOnly(9, 0), new TimeOnly(12, 0))],
        busy);

    private static DateTime At(int utcHour) => Date.ToDateTime(new TimeOnly(utcHour, 0), DateTimeKind.Utc);

    private static DateTime[] Starts(IReadOnlyList<Domain.Scheduling.AvailableSlot> slots) => [.. slots.Select(slot => slot.StartUtc)];
}
