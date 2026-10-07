using Rendivo.Domain.Tenants;

namespace Rendivo.Domain.UnitTests.Tenants;

/// <summary>The allowed values of the booking settings in docs/specification.md § 4.</summary>
[Trait("Feature", "F-020")]
public class BookingPolicyTests
{
    [Fact]
    public void The_defaults_are_2_hours_ahead_60_days_ahead_24_hours_to_cancel_1_guest_booking_and_15_minute_slots()
    {
        var policy = BookingPolicy.Default;

        policy.LeadTime.ShouldBe(TimeSpan.FromHours(2));
        policy.BookingWindow.ShouldBe(TimeSpan.FromDays(60));
        policy.CancellationDeadline.ShouldBe(TimeSpan.FromHours(24));
        policy.MaxGuestBookingsPerDay.ShouldBe(1);
        policy.SlotInterval.ShouldBe(TimeSpan.FromMinutes(15));
    }

    [Fact]
    public void The_lowest_allowed_values_are_accepted()
    {
        var policy = new BookingPolicy(TimeSpan.Zero, TimeSpan.FromDays(1), TimeSpan.Zero, 0, TimeSpan.FromMinutes(5));

        policy.MaxGuestBookingsPerDay.ShouldBe(0);
    }

    [Fact]
    public void The_highest_allowed_values_are_accepted()
    {
        var policy = new BookingPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(365), TimeSpan.FromDays(30), 10, TimeSpan.FromMinutes(120));

        policy.BookingWindow.ShouldBe(TimeSpan.FromDays(365));
    }

    public static TheoryData<TimeSpan, TimeSpan, TimeSpan, int> OutOfRange => new()
    {
        { TimeSpan.FromMinutes(-1), TimeSpan.FromDays(60), TimeSpan.FromHours(24), 1 },
        { TimeSpan.FromDays(30) + TimeSpan.FromMinutes(1), TimeSpan.FromDays(60), TimeSpan.FromHours(24), 1 },
        { TimeSpan.FromHours(2), TimeSpan.FromDays(1) - TimeSpan.FromMinutes(1), TimeSpan.FromHours(24), 1 },
        { TimeSpan.FromHours(2), TimeSpan.FromDays(366), TimeSpan.FromHours(24), 1 },
        { TimeSpan.FromHours(2), TimeSpan.FromDays(60), TimeSpan.FromMinutes(-1), 1 },
        { TimeSpan.FromHours(2), TimeSpan.FromDays(60), TimeSpan.FromDays(31), 1 },
        { TimeSpan.FromHours(2), TimeSpan.FromDays(60), TimeSpan.FromHours(24), -1 },
        { TimeSpan.FromHours(2), TimeSpan.FromDays(60), TimeSpan.FromHours(24), 11 },
        { TimeSpan.FromSeconds(90), TimeSpan.FromDays(60), TimeSpan.FromHours(24), 1 },
    };

    [Theory]
    [MemberData(nameof(OutOfRange))]
    public void Values_outside_the_allowed_ranges_are_rejected(TimeSpan leadTime, TimeSpan bookingWindow, TimeSpan deadline, int guests)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new BookingPolicy(leadTime, bookingWindow, deadline, guests, TimeSpan.FromMinutes(15)));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(121)]
    public void The_slot_interval_is_5_to_120_minutes(int minutes)
    {
        Should.Throw<ArgumentOutOfRangeException>(
            () => new BookingPolicy(TimeSpan.FromHours(2), TimeSpan.FromDays(60), TimeSpan.FromHours(24), 1, TimeSpan.FromMinutes(minutes)));
    }

    [Fact]
    public void The_booking_window_must_be_longer_than_the_lead_time()
    {
        Should.Throw<ArgumentOutOfRangeException>(
            () => new BookingPolicy(TimeSpan.FromDays(2), TimeSpan.FromDays(2), TimeSpan.Zero, 1, TimeSpan.FromMinutes(15)));
    }
}
