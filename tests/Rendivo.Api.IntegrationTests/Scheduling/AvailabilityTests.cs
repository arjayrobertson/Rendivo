using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Auth;
using Rendivo.Application.Catalog;
using Rendivo.Application.Scheduling;
using Rendivo.Application.Staff;

namespace Rendivo.Api.IntegrationTests.Scheduling;

[Trait("Feature", "F-040")]
public class AvailabilityTests(SqlServerFixture sqlServer)
{
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");

    /// <summary>Ten days from today in Manila: inside the booking window and well past the lead time.</summary>
    private static readonly DateOnly Day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Manila)).AddDays(10);

    [Fact]
    [Trait("Rule", "AVL-001")]
    [Trait("Rule", "AVL-006")]
    public async Task Slots_are_in_UTC_with_the_businesss_time_zone()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await SetUpAsync(client);

        var availability = await GetAsync(client, setup);

        availability.TimeZoneId.ShouldBe("Asia/Manila");
        availability.Date.ShouldBe(Day);
        availability.ServiceId.ShouldBe(setup.Service.Id);
        availability.StaffMemberId.ShouldBe(setup.StaffMember.Id);

        // 09:00–11:00 in Manila is 01:00–03:00 UTC; a 60-minute service can start every 15 minutes until 10:00.
        availability.Slots.Select(slot => slot.StartUtc).ShouldBe(
            Enumerable.Range(0, 5).Select(i => Utc(1, 0).AddMinutes(15 * i)));
        availability.Slots.ShouldAllBe(slot => slot.EndUtc == slot.StartUtc.AddMinutes(60));
    }

    [Fact]
    [Trait("Rule", "AVL-004")]
    public async Task Slots_follow_the_businesss_slot_interval()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await SetUpAsync(client);
        await client.SendAsync(HttpMethod.Put, "/tenant/settings", new
        {
            name = setup.Owner.Tenant!.Name,
            timeZoneId = "Asia/Manila",
            leadTimeMinutes = 120,
            bookingWindowDays = 60,
            cancellationDeadlineMinutes = 1440,
            maxGuestBookingsPerDay = 1,
            slotIntervalMinutes = 30,
        }, setup.Owner.AccessToken);

        var availability = await GetAsync(client, setup);

        availability.Slots.Select(slot => slot.StartUtc).ShouldBe([Utc(1, 0), Utc(1, 30), Utc(2, 0)]);
    }

    [Fact]
    [Trait("Rule", "AVL-003")]
    [Trait("Rule", "SCH-004")]
    public async Task Time_off_removes_the_slots_it_overlaps()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await SetUpAsync(client);
        await client.SendAsync(
            HttpMethod.Post, $"/staff/{setup.StaffMember.Id}/time-off", new { startUtc = Utc(1, 0), endUtc = Utc(1, 30) }, setup.Owner.AccessToken);

        var availability = await GetAsync(client, setup);

        availability.Slots.Select(slot => slot.StartUtc).ShouldBe([Utc(1, 30), Utc(1, 45), Utc(2, 0)]);
    }

    [Fact]
    [Trait("Rule", "AVL-005")]
    public async Task Dates_past_the_booking_window_have_no_slots()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await SetUpAsync(client, Day.AddDays(63));

        (await GetAsync(client, setup, Day.AddDays(63))).Slots.ShouldBeEmpty();
    }

    [Fact]
    [Trait("Rule", "SVC-002")]
    [Trait("Rule", "SVC-006")]
    [Trait("Rule", "SVC-007")]
    public async Task Only_active_staff_offering_an_active_service_have_slots()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await SetUpAsync(client);
        var unassigned = await client.CreateServiceAsync(setup.Owner.AccessToken);
        var path = $"/t/{setup.Owner.Tenant!.Slug}/availability?staffMemberId={setup.StaffMember.Id}&date={Day:yyyy-MM-dd}";

        var notOffered = await client.GetAsync($"{path}&serviceId={unassigned.Id}", TestContext.Current.CancellationToken);
        await client.SendAsync(HttpMethod.Post, $"/services/{setup.Service.Id}/deactivate", token: setup.Owner.AccessToken);
        var inactiveService = await client.GetAsync($"{path}&serviceId={setup.Service.Id}", TestContext.Current.CancellationToken);
        await client.SendAsync(HttpMethod.Post, $"/services/{setup.Service.Id}/activate", token: setup.Owner.AccessToken);
        await client.SendAsync(HttpMethod.Post, $"/staff/{setup.StaffMember.Id}/deactivate", token: setup.Owner.AccessToken);
        var inactiveStaff = await client.GetAsync($"{path}&serviceId={setup.Service.Id}", TestContext.Current.CancellationToken);

        foreach (var response in new[] { notOffered, inactiveService, inactiveStaff })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            (await response.ProblemCodeAsync()).ShouldBe("Booking.ServiceNotOffered");
        }
    }

    [Fact]
    [Trait("Rule", "TEN-005")]
    public async Task Unknown_or_another_businesss_services_and_staff_are_not_found()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await SetUpAsync(client);
        var other = await SetUpAsync(client);
        var path = $"/t/{setup.Owner.Tenant!.Slug}/availability?date={Day:yyyy-MM-dd}";

        var othersService = await client.GetAsync(
            $"{path}&serviceId={other.Service.Id}&staffMemberId={setup.StaffMember.Id}", TestContext.Current.CancellationToken);
        var othersStaff = await client.GetAsync(
            $"{path}&serviceId={setup.Service.Id}&staffMemberId={other.StaffMember.Id}", TestContext.Current.CancellationToken);

        (await othersService.ProblemCodeAsync()).ShouldBe("Service.NotFound");
        (await othersStaff.ProblemCodeAsync()).ShouldBe("Staff.NotFound");
    }

    [Fact]
    public async Task The_service_staff_member_and_date_are_required()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();

        var missing = await client.GetAsync($"/t/{owner.Tenant!.Slug}/availability", TestContext.Current.CancellationToken);
        var badDate = await client.GetAsync(
            $"/t/{owner.Tenant.Slug}/availability?serviceId={Guid.NewGuid()}&staffMemberId={Guid.NewGuid()}&date=19-10-2026",
            TestContext.Current.CancellationToken);

        (await missing.ReadAsync<ValidationProblem>()).Errors.Keys.ShouldBe(["serviceId", "staffMemberId", "date"], ignoreOrder: true);
        badDate.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    [Trait("Feature", "F-047")]
    public async Task Booking_pages_list_active_services_and_the_staff_who_offer_them()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await SetUpAsync(client);
        var retired = await client.CreateServiceAsync(setup.Owner.AccessToken, "Retired service");
        await client.SendAsync(HttpMethod.Post, $"/services/{retired.Id}/deactivate", token: setup.Owner.AccessToken);
        var colleague = await client.CreateStaffMemberAsync(setup.Owner.AccessToken, "Colleague without services");
        var slug = setup.Owner.Tenant!.Slug;

        var services = await (await client.GetAsync($"/t/{slug}/services", TestContext.Current.CancellationToken))
            .ReadAsync<List<PublicServiceResponse>>();
        var everyone = await (await client.GetAsync($"/t/{slug}/staff", TestContext.Current.CancellationToken))
            .ReadAsync<List<PublicStaffMemberResponse>>();
        var offeringTheService = await (await client.GetAsync($"/t/{slug}/staff?serviceId={setup.Service.Id}", TestContext.Current.CancellationToken))
            .ReadAsync<List<PublicStaffMemberResponse>>();

        services.ShouldBe([new PublicServiceResponse(setup.Service.Id, setup.Service.Name, 60, setup.Service.Price, 0m)]);
        everyone.Select(staff => staff.Id).ShouldBe([colleague.Id, setup.StaffMember.Id], ignoreOrder: true);
        offeringTheService.ShouldBe([new PublicStaffMemberResponse(setup.StaffMember.Id, setup.StaffMember.DisplayName)]);
    }

    /// <summary>A business with one 60-minute service, offered by one staff member working 09:00–11:00 on the day.</summary>
    private static async Task<Setup> SetUpAsync(HttpClient client, DateOnly? day = null)
    {
        var owner = await client.RegisterAsync();
        var service = await client.CreateServiceAsync(owner.AccessToken, durationMinutes: 60, bufferMinutes: 0);
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);
        await client.SendAsync(HttpMethod.Put, $"/staff/{staffMember.Id}/services", new { serviceIds = new[] { service.Id } }, owner.AccessToken);
        var hours = await client.SendAsync(HttpMethod.Put, $"/staff/{staffMember.Id}/working-hours", new
        {
            ranges = new[] { new { dayOfWeek = (day ?? Day).DayOfWeek.ToString(), start = "09:00", end = "11:00" } },
        }, owner.AccessToken);
        hours.StatusCode.ShouldBe(HttpStatusCode.OK);

        return new Setup(owner, service, staffMember);
    }

    private static async Task<AvailabilityResponse> GetAsync(HttpClient client, Setup setup, DateOnly? day = null)
    {
        var response = await client.GetAsync(
            $"/t/{setup.Owner.Tenant!.Slug}/availability?serviceId={setup.Service.Id}&staffMemberId={setup.StaffMember.Id}&date={day ?? Day:yyyy-MM-dd}",
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return await response.ReadAsync<AvailabilityResponse>();
    }

    /// <summary>A time on <see cref="Day"/> in UTC; Manila is UTC+8, so 09:00 there is 01:00 UTC.</summary>
    private static DateTime Utc(int hour, int minute) =>
        Day.ToDateTime(new TimeOnly(hour, minute), DateTimeKind.Utc);

    private sealed record Setup(SessionResponse Owner, ServiceResponse Service, StaffMemberResponse StaffMember);
}
