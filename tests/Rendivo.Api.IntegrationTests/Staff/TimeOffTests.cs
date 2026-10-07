using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Staff;

namespace Rendivo.Api.IntegrationTests.Staff;

[Trait("Feature", "F-030")]
public class TimeOffTests(SqlServerFixture sqlServer)
{
    private static readonly DateTime StartOfThisMonth = new(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    [Trait("Rule", "AUTH-005")]
    [Trait("Rule", "SCH-004")]
    public async Task Staff_add_list_and_remove_their_own_time_off()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var (staffMember, staff) = await client.CreateSignedInStaffMemberAsync(owner);
        var path = $"/staff/{staffMember.Id}/time-off";
        var start = StartOfThisMonth.AddMonths(1);

        var added = await client.SendAsync(HttpMethod.Post, path, new
        {
            startUtc = start,
            endUtc = start.AddDays(3),
            reason = " Conference ",
        }, staff.AccessToken);
        var addedResponse = await added.ReadAsync<AddedTimeOffResponse>();
        var timeOff = addedResponse.TimeOff;
        var listed = await (await client.SendAsync(HttpMethod.Get, path, token: staff.AccessToken)).ReadAsync<List<TimeOffResponse>>();
        var removed = await client.SendAsync(HttpMethod.Delete, $"{path}/{timeOff.Id}", token: staff.AccessToken);
        var afterRemoval = await (await client.SendAsync(HttpMethod.Get, path, token: staff.AccessToken)).ReadAsync<List<TimeOffResponse>>();

        added.StatusCode.ShouldBe(HttpStatusCode.Created);
        timeOff.ShouldBe(new TimeOffResponse(timeOff.Id, staffMember.Id, start, start.AddDays(3), "Conference"));
        addedResponse.OverlappingAppointments.ShouldBeEmpty();
        listed.ShouldBe([timeOff]);
        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        afterRemoval.ShouldBeEmpty();
    }

    [Fact]
    [Trait("Rule", "AUTH-005")]
    public async Task Staff_cannot_touch_a_colleagues_time_off()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var (_, staff) = await client.CreateSignedInStaffMemberAsync(owner);
        var colleague = await client.CreateStaffMemberAsync(owner.AccessToken);
        var path = $"/staff/{colleague.Id}/time-off";
        var colleaguesTimeOff = await (await client.SendAsync(
            HttpMethod.Post, path, new { startUtc = StartOfThisMonth.AddMonths(1), endUtc = StartOfThisMonth.AddMonths(1).AddHours(4) }, owner.AccessToken))
            .ReadAsync<AddedTimeOffResponse>();

        var responses = new[]
        {
            await client.SendAsync(HttpMethod.Post, path, new { startUtc = StartOfThisMonth.AddMonths(2), endUtc = StartOfThisMonth.AddMonths(2).AddHours(1) }, staff.AccessToken),
            await client.SendAsync(HttpMethod.Get, path, token: staff.AccessToken),
            await client.SendAsync(HttpMethod.Delete, $"{path}/{colleaguesTimeOff.TimeOff.Id}", token: staff.AccessToken),
        };

        foreach (var response in responses)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await response.ProblemCodeAsync()).ShouldBe("Auth.Forbidden");
        }
    }

    [Fact]
    [Trait("Rule", "AUTH-005")]
    public async Task Owners_manage_anyones_time_off()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);

        var response = await client.SendAsync(
            HttpMethod.Post, $"/staff/{staffMember.Id}/time-off", new { startUtc = StartOfThisMonth, endUtc = StartOfThisMonth.AddDays(1) }, owner.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Time_off_must_be_UTC_and_end_after_it_starts()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);
        var path = $"/staff/{staffMember.Id}/time-off";

        var withOffset = await client.SendAsync(
            HttpMethod.Post, path, new { startUtc = "2030-01-01T09:00:00+08:00", endUtc = "2030-01-01T17:00:00+08:00" }, owner.AccessToken);
        var backwards = await client.SendAsync(
            HttpMethod.Post, path, new { startUtc = "2030-01-02T00:00:00Z", endUtc = "2030-01-01T00:00:00Z" }, owner.AccessToken);

        (await withOffset.ReadAsync<ValidationProblem>()).Errors.Keys.ShouldBe(["startUtc", "endUtc"], ignoreOrder: true);
        (await backwards.ReadAsync<ValidationProblem>()).Errors.Keys.ShouldBe(["endUtc"]);
    }

    [Fact]
    public async Task Past_time_off_is_listed_only_when_asked_for()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);
        var path = $"/staff/{staffMember.Id}/time-off";
        var lastYear = StartOfThisMonth.AddYears(-1);
        await client.SendAsync(HttpMethod.Post, path, new { startUtc = lastYear, endUtc = lastYear.AddDays(2) }, owner.AccessToken);

        var current = await (await client.SendAsync(HttpMethod.Get, path, token: owner.AccessToken)).ReadAsync<List<TimeOffResponse>>();
        var sinceTwoYearsAgo = await (await client.SendAsync(
            HttpMethod.Get, $"{path}?fromUtc={StartOfThisMonth.AddYears(-2):yyyy-MM-ddTHH:mm:ssZ}", token: owner.AccessToken)).ReadAsync<List<TimeOffResponse>>();

        current.ShouldBeEmpty();
        sinceTwoYearsAgo.ShouldHaveSingleItem().StartUtc.ShouldBe(lastYear);
    }

    [Fact]
    public async Task Removing_needs_the_time_offs_own_staff_member()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var first = await client.CreateStaffMemberAsync(owner.AccessToken);
        var second = await client.CreateStaffMemberAsync(owner.AccessToken);
        var timeOff = await (await client.SendAsync(
            HttpMethod.Post, $"/staff/{first.Id}/time-off", new { startUtc = StartOfThisMonth, endUtc = StartOfThisMonth.AddDays(1) }, owner.AccessToken))
            .ReadAsync<AddedTimeOffResponse>();

        var response = await client.SendAsync(HttpMethod.Delete, $"/staff/{second.Id}/time-off/{timeOff.TimeOff.Id}", token: owner.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.ProblemCodeAsync()).ShouldBe("TimeOff.NotFound");
    }
}
