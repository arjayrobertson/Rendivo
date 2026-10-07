using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Staff;

namespace Rendivo.Api.IntegrationTests.Staff;

[Trait("Feature", "F-023")]
public class WorkingHoursTests(SqlServerFixture sqlServer)
{
    [Fact]
    [Trait("Rule", "SCH-001")]
    [Trait("Rule", "SCH-002")]
    public async Task An_owner_sets_a_week_with_a_lunch_break()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);

        var set = await client.SendAsync(HttpMethod.Put, $"/staff/{staffMember.Id}/working-hours", new
        {
            ranges = new[]
            {
                new { dayOfWeek = "Tuesday", start = "10:00", end = "18:00" },
                new { dayOfWeek = "Monday", start = "13:00", end = "17:00" },
                new { dayOfWeek = "Monday", start = "09:00", end = "13:00" },
            },
        }, owner.AccessToken);
        var read = await client.SendAsync(HttpMethod.Get, $"/staff/{staffMember.Id}/working-hours", token: owner.AccessToken);

        set.StatusCode.ShouldBe(HttpStatusCode.OK, await set.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var expected = new WorkingHoursRangeResponse[]
        {
            new(DayOfWeek.Monday, "09:00", "13:00"),
            new(DayOfWeek.Monday, "13:00", "17:00"),
            new(DayOfWeek.Tuesday, "10:00", "18:00"),
        };
        (await set.ReadAsync<WorkingHoursResponse>()).Ranges.ShouldBe(expected);
        (await read.ReadAsync<WorkingHoursResponse>()).Ranges.ShouldBe(expected);
    }

    [Fact]
    public async Task Setting_hours_replaces_the_whole_week()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);
        var path = $"/staff/{staffMember.Id}/working-hours";
        await client.SendAsync(HttpMethod.Put, path, new { ranges = new[] { new { dayOfWeek = "Friday", start = "08:00", end = "12:00" } } }, owner.AccessToken);

        var cleared = await client.SendAsync(HttpMethod.Put, path, new { ranges = Array.Empty<object>() }, owner.AccessToken);

        (await cleared.ReadAsync<WorkingHoursResponse>()).Ranges.ShouldBeEmpty();
        (await (await client.SendAsync(HttpMethod.Get, path, token: owner.AccessToken)).ReadAsync<WorkingHoursResponse>()).Ranges.ShouldBeEmpty();
    }

    [Fact]
    [Trait("Rule", "SCH-002")]
    public async Task Ranges_on_the_same_day_must_not_overlap()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);

        var response = await client.SendAsync(HttpMethod.Put, $"/staff/{staffMember.Id}/working-hours", new
        {
            ranges = new[]
            {
                new { dayOfWeek = "Monday", start = "09:00", end = "13:00" },
                new { dayOfWeek = "Monday", start = "12:30", end = "17:00" },
            },
        }, owner.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ReadAsync<ValidationProblem>()).Errors.Keys.ShouldBe(["ranges"]);
    }

    [Fact]
    [Trait("Rule", "SCH-003")]
    public async Task A_range_must_end_after_it_starts_on_the_same_day()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);

        var response = await client.SendAsync(HttpMethod.Put, $"/staff/{staffMember.Id}/working-hours", new
        {
            ranges = new object[]
            {
                new { dayOfWeek = "Saturday", start = "22:00", end = "02:00" },
                new { dayOfWeek = "Sunday", start = "9am", end = "17:00" },
                new { start = "09:00", end = "09:00" },
            },
        }, owner.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ReadAsync<ValidationProblem>()).Errors.Keys
            .ShouldBe(["ranges[0].end", "ranges[1].start", "ranges[2].dayOfWeek", "ranges[2].end"], ignoreOrder: true);
    }

    [Fact]
    public async Task Staff_read_their_own_hours_but_only_owners_set_them()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var (staffMember, staffSession) = await client.CreateSignedInStaffMemberAsync(owner);
        var colleague = await client.CreateStaffMemberAsync(owner.AccessToken);

        var readOwn = await client.SendAsync(HttpMethod.Get, $"/staff/{staffMember.Id}/working-hours", token: staffSession.AccessToken);
        var readColleague = await client.SendAsync(HttpMethod.Get, $"/staff/{colleague.Id}/working-hours", token: staffSession.AccessToken);
        var setOwn = await client.SendAsync(
            HttpMethod.Put, $"/staff/{staffMember.Id}/working-hours", new { ranges = Array.Empty<object>() }, staffSession.AccessToken);

        readOwn.StatusCode.ShouldBe(HttpStatusCode.OK);
        readColleague.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await readColleague.ProblemCodeAsync()).ShouldBe("Auth.Forbidden");
        setOwn.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
