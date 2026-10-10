using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Dashboard;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Dashboard;

/// <summary>Owners see their business's statistics (F-025).</summary>
public class DashboardTests(SqlServerFixture sqlServer)
{
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Manila));

    [Fact]
    [Trait("Rule", "DSH-001")]
    [Trait("Rule", "DSH-002")]
    [Trait("Rule", "DSH-003")]
    [Trait("Feature", "F-025")]
    public async Task An_owner_sees_the_business_statistics_for_a_period()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var yesterday = Today.AddDays(-1);

        // Completed yesterday, booked and cancelled on Day; another business's booking isn't counted.
        var done = await setup.BookOkAsync(client, At(9, 0));
        await sqlServer.MoveAppointmentAsync(done.Id, At(9, 0, yesterday));
        (await client.SendAsync(HttpMethod.Post, $"/appointments/{done.Id}/complete", new { }, setup.OwnerToken))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        var cancelled = await setup.BookOkAsync(client, At(9, 0));
        await setup.BookOkAsync(client, At(10, 15));
        (await client.SendAsync(HttpMethod.Post, $"/appointments/{cancelled.Id}/cancel", new { }, setup.OwnerToken))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        var other = await CreateAsync(client);
        await other.BookOkAsync(client, At(9, 0));

        var response = await client.SendAsync(HttpMethod.Get, $"/dashboard?from={yesterday:yyyy-MM-dd}&to={Day:yyyy-MM-dd}", token: setup.OwnerToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var dashboard = await response.ReadAsync<DashboardResponse>();
        dashboard.ShouldSatisfyAllConditions(
            result => result.TimeZoneId.ShouldBe("Asia/Manila"),
            result => (result.From, result.To).ShouldBe((yesterday, Day)),
            result => result.Totals.ShouldBe(new DashboardTotals(
                Booked: 2, Pending: 0, Completed: 1, NoShows: 0, Cancelled: 1, LateCancellations: 0, Expired: 0,
                NoShowRate: 0m, CompletedRevenue: 1_200m)),
            result => result.Days.Count.ShouldBe(Day.DayNumber - yesterday.DayNumber + 1),
            result => result.Days[0].ShouldBe(new DashboardDay(yesterday, Booked: 1, Completed: 1, NoShows: 0, Cancelled: 0)),
            result => result.Days[^1].ShouldBe(new DashboardDay(Day, Booked: 1, Completed: 0, NoShows: 0, Cancelled: 1)),
            result => result.Staff.ShouldBe([new DashboardStaffMember(setup.StaffMember.Id, setup.StaffMember.DisplayName, 2, 2m, 1, 0)]));
    }

    [Fact]
    [Trait("Rule", "DSH-001")]
    public async Task The_period_defaults_to_the_30_days_ending_today()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();

        var dashboard = await (await client.SendAsync(HttpMethod.Get, "/dashboard", token: owner.AccessToken)).ReadAsync<DashboardResponse>();

        // Read either side of midnight in Manila, today may have changed.
        dashboard.To.ShouldBeInRange(Today.AddDays(-1), Today);
        dashboard.From.ShouldBe(dashboard.To.AddDays(-29));
        dashboard.Days.Count.ShouldBe(30);
        dashboard.Totals.Booked.ShouldBe(0);
        dashboard.Staff.ShouldBeEmpty();
    }

    [Fact]
    [Trait("Rule", "DSH-001")]
    public async Task A_period_ends_on_or_after_it_starts_and_spans_at_most_366_days()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();

        var backwards = await client.SendAsync(HttpMethod.Get, "/dashboard?from=2026-10-10&to=2026-10-09", token: owner.AccessToken);
        var tooLong = await client.SendAsync(HttpMethod.Get, "/dashboard?from=2026-01-01&to=2027-01-02", token: owner.AccessToken);
        var longest = await client.SendAsync(HttpMethod.Get, "/dashboard?from=2026-01-01&to=2027-01-01", token: owner.AccessToken);

        (await backwards.ProblemCodeAsync()).ShouldBe("Validation");
        (await tooLong.ProblemCodeAsync()).ShouldBe("Validation");
        longest.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await longest.ReadAsync<DashboardResponse>()).Days.Count.ShouldBe(366);
    }

    [Fact]
    [Trait("Rule", "DSH-001")]
    public async Task Staff_cannot_see_the_statistics()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var (_, staff) = await client.CreateSignedInStaffMemberAsync(owner);

        var response = await client.SendAsync(HttpMethod.Get, "/dashboard", token: staff.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.ProblemCodeAsync()).ShouldBe("Auth.Forbidden");
    }
}
