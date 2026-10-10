using Rendivo.Application.Dashboard;
using Rendivo.Domain.Booking;

namespace Rendivo.Application.UnitTests.Dashboard;

public class DashboardCalculatorTests
{
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");
    private static readonly DateOnly From = new(2026, 10, 1);
    private static readonly DateOnly To = new(2026, 10, 3);
    private static readonly Guid Ana = Guid.CreateVersion7();
    private static readonly Guid Ben = Guid.CreateVersion7();

    private static readonly Dictionary<Guid, string> Names = new() { [Ana] = "Ana", [Ben] = "Ben" };

    [Fact]
    [Trait("Rule", "DSH-001")]
    public void Appointments_count_on_the_local_date_they_start()
    {
        // 07:30 in Manila on 2 October is 23:30 UTC on 1 October; 08:30 on 4 October is outside the period.
        var result = Compute(
            Fact(Ana, Local(2, 7, 30), AppointmentStatus.Confirmed),
            Fact(Ana, Local(4, 8, 30), AppointmentStatus.Confirmed),
            Fact(Ana, Local(1, 0, 0).AddMinutes(-30), AppointmentStatus.Confirmed));

        result.Days.Select(day => (day.Date, day.Booked)).ShouldBe([(From, 0), (From.AddDays(1), 1), (To, 0)]);
        result.Totals.Booked.ShouldBe(1);
    }

    [Fact]
    [Trait("Rule", "DSH-002")]
    public void Totals_count_each_status_with_the_no_show_rate_and_completed_revenue()
    {
        var result = Compute(
            Fact(Ana, Local(1, 9, 0), AppointmentStatus.Completed, price: 1_500m),
            Fact(Ana, Local(1, 10, 0), AppointmentStatus.Completed, price: 800m),
            Fact(Ana, Local(1, 11, 0), AppointmentStatus.NoShow, price: 1_000m),
            Fact(Ben, Local(2, 9, 0), AppointmentStatus.Confirmed),
            Fact(Ben, Local(2, 10, 0), AppointmentStatus.Pending),
            Fact(Ben, Local(2, 11, 0), AppointmentStatus.Cancelled, late: true),
            Fact(Ben, Local(3, 9, 0), AppointmentStatus.Cancelled),
            Fact(Ben, Local(3, 10, 0), AppointmentStatus.Expired));

        result.Totals.ShouldBe(new DashboardTotals(
            Booked: 4, Pending: 1, Completed: 2, NoShows: 1, Cancelled: 2, LateCancellations: 1, Expired: 1,
            NoShowRate: 0.333m, CompletedRevenue: 2_300m));
        result.Days[0].ShouldBe(new DashboardDay(From, Booked: 3, Completed: 2, NoShows: 1, Cancelled: 0));
        result.Days[2].ShouldBe(new DashboardDay(To, Booked: 0, Completed: 0, NoShows: 0, Cancelled: 1));
    }

    [Fact]
    [Trait("Rule", "DSH-002")]
    public void There_is_no_no_show_rate_without_outcomes()
    {
        var result = Compute(Fact(Ana, Local(1, 9, 0), AppointmentStatus.Confirmed));

        result.Totals.NoShowRate.ShouldBeNull();
        result.Totals.CompletedRevenue.ShouldBe(0m);
    }

    [Fact]
    [Trait("Rule", "DSH-003")]
    public void Staff_are_ordered_by_booked_hours()
    {
        var result = Compute(
            Fact(Ana, Local(1, 9, 0), AppointmentStatus.Completed, minutes: 30),
            Fact(Ana, Local(1, 10, 0), AppointmentStatus.NoShow, minutes: 30),
            Fact(Ana, Local(1, 11, 0), AppointmentStatus.Cancelled, minutes: 240),
            Fact(Ben, Local(2, 9, 0), AppointmentStatus.Confirmed, minutes: 90));

        result.Staff.ShouldBe(
        [
            new DashboardStaffMember(Ben, "Ben", Booked: 1, BookedHours: 1.5m, Completed: 0, NoShows: 0),
            new DashboardStaffMember(Ana, "Ana", Booked: 2, BookedHours: 1m, Completed: 1, NoShows: 1),
        ]);
    }

    private static DashboardResponse Compute(params AppointmentFact[] appointments) =>
        DashboardCalculator.Compute(appointments, Names, From, To, Manila);

    private static DateTime Local(int day, int hour, int minute) =>
        TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 10, day, hour, minute, 0, DateTimeKind.Unspecified), Manila);

    private static AppointmentFact Fact(
        Guid staffMemberId,
        DateTime startUtc,
        AppointmentStatus status,
        int minutes = 60,
        decimal price = 1_000m,
        bool late = false) =>
        new(staffMemberId, startUtc, startUtc.AddMinutes(minutes), status, late, price);
}
