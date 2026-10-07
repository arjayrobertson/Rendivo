using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Tenants;

namespace Rendivo.Api.IntegrationTests.Tenants;

[Trait("Feature", "F-020")]
public class TenantSettingsTests(SqlServerFixture sqlServer)
{
    [Fact]
    public async Task A_new_business_has_the_default_settings()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();

        var response = await client.SendAsync(HttpMethod.Get, "/tenant/settings", token: owner.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.ReadAsync<TenantSettingsResponse>()).ShouldBe(new TenantSettingsResponse(
            owner.Tenant!.Name, owner.Tenant.Slug, "Asia/Manila",
            LeadTimeMinutes: 120, BookingWindowDays: 60, CancellationDeadlineMinutes: 1440, MaxGuestBookingsPerDay: 1,
            SlotIntervalMinutes: 15));
    }

    [Fact]
    public async Task An_owner_changes_the_settings_and_they_are_kept()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var changes = new
        {
            name = "Smile Dental Makati",
            timeZoneId = "America/New_York",
            leadTimeMinutes = 30,
            bookingWindowDays = 90,
            cancellationDeadlineMinutes = 720,
            maxGuestBookingsPerDay = 0,
            slotIntervalMinutes = 20,
        };

        var update = await client.SendAsync(HttpMethod.Put, "/tenant/settings", changes, owner.AccessToken);
        var reread = await client.SendAsync(HttpMethod.Get, "/tenant/settings", token: owner.AccessToken);

        update.StatusCode.ShouldBe(HttpStatusCode.OK);
        var expected = new TenantSettingsResponse("Smile Dental Makati", owner.Tenant!.Slug, "America/New_York", 30, 90, 720, 0, 20);
        (await update.ReadAsync<TenantSettingsResponse>()).ShouldBe(expected);
        (await reread.ReadAsync<TenantSettingsResponse>()).ShouldBe(expected);
    }

    [Fact]
    public async Task Missing_or_out_of_range_settings_are_reported_per_field()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();

        var response = await client.SendAsync(HttpMethod.Put, "/tenant/settings", new
        {
            name = "Smile Dental",
            timeZoneId = "Asia/Manila",
            leadTimeMinutes = 50_000,
            bookingWindowDays = 400,
        }, owner.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemCodeAsync()).ShouldBe("Validation");
        (await response.ReadAsync<ValidationProblem>()).Errors.Keys.ShouldBe(
            ["leadTimeMinutes", "bookingWindowDays", "cancellationDeadlineMinutes", "maxGuestBookingsPerDay", "slotIntervalMinutes"],
            ignoreOrder: true);
    }

    [Fact]
    [Trait("Rule", "TEN-005")]
    public async Task An_owner_only_ever_changes_their_own_business()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var ownerA = await client.RegisterAsync();
        var ownerB = await client.RegisterAsync();

        await client.SendAsync(HttpMethod.Put, "/tenant/settings", new
        {
            name = "Renamed by A",
            timeZoneId = "Asia/Tokyo",
            leadTimeMinutes = 0,
            bookingWindowDays = 10,
            cancellationDeadlineMinutes = 0,
            maxGuestBookingsPerDay = 3,
            slotIntervalMinutes = 30,
        }, ownerA.AccessToken);

        var settingsB = await (await client.SendAsync(HttpMethod.Get, "/tenant/settings", token: ownerB.AccessToken))
            .ReadAsync<TenantSettingsResponse>();
        settingsB.Name.ShouldBe(ownerB.Tenant!.Name);
        settingsB.TimeZoneId.ShouldBe("Asia/Manila");
        settingsB.MaxGuestBookingsPerDay.ShouldBe(1);
    }
}
