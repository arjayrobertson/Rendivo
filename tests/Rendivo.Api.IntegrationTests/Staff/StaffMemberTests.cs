using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Staff;

namespace Rendivo.Api.IntegrationTests.Staff;

[Trait("Feature", "F-022")]
public class StaffMemberTests(SqlServerFixture sqlServer)
{
    [Fact]
    [Trait("Rule", "SVC-005")]
    public async Task A_staff_member_can_exist_without_an_account()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();

        var response = await client.SendAsync(HttpMethod.Post, "/staff", new { displayName = " Dr. Maria Santos " }, owner.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = await response.ReadAsync<StaffMemberResponse>();
        created.ShouldSatisfyAllConditions(
            staffMember => staffMember.DisplayName.ShouldBe("Dr. Maria Santos"),
            staffMember => staffMember.IsActive.ShouldBeTrue(),
            staffMember => staffMember.HasAccount.ShouldBeFalse(),
            staffMember => staffMember.ServiceIds.ShouldBeEmpty());
        response.Headers.Location?.ToString().ShouldBe($"/staff/{created.Id}");
    }

    [Fact]
    [Trait("Rule", "SVC-006")]
    public async Task An_owner_sets_the_services_a_staff_member_offers()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var cleaning = await client.CreateServiceAsync(owner.AccessToken);
        var whitening = await client.CreateServiceAsync(owner.AccessToken);
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);

        var both = await AssignAsync(client, owner.AccessToken, staffMember.Id, cleaning.Id, whitening.Id, cleaning.Id);
        var one = await AssignAsync(client, owner.AccessToken, staffMember.Id, whitening.Id);
        var none = await AssignAsync(client, owner.AccessToken, staffMember.Id);

        both.ServiceIds.ShouldBe(new[] { cleaning.Id, whitening.Id }.Order(), ignoreOrder: false);
        one.ServiceIds.ShouldBe([whitening.Id]);
        none.ServiceIds.ShouldBeEmpty();
    }

    [Fact]
    [Trait("Rule", "TEN-005")]
    public async Task Only_the_businesss_own_services_can_be_assigned()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var otherOwner = await client.RegisterAsync();
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);
        var othersService = await client.CreateServiceAsync(otherOwner.AccessToken);

        var foreign = await client.SendAsync(
            HttpMethod.Put, $"/staff/{staffMember.Id}/services", new { serviceIds = new[] { othersService.Id } }, owner.AccessToken);
        var unknown = await client.SendAsync(
            HttpMethod.Put, $"/staff/{staffMember.Id}/services", new { serviceIds = new[] { Guid.NewGuid() } }, owner.AccessToken);

        foreach (var response in new[] { foreign, unknown })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            (await response.ProblemCodeAsync()).ShouldBe("Service.NotFound");
        }
    }

    [Fact]
    public async Task An_owner_renames_deactivates_and_reactivates_a_staff_member()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);

        var renamed = await (await client.SendAsync(HttpMethod.Put, $"/staff/{staffMember.Id}", new { displayName = "Dr. Reyes" }, owner.AccessToken))
            .ReadAsync<StaffMemberResponse>();
        var deactivated = await (await client.SendAsync(HttpMethod.Post, $"/staff/{staffMember.Id}/deactivate", token: owner.AccessToken))
            .ReadAsync<StaffMemberResponse>();
        var reactivated = await (await client.SendAsync(HttpMethod.Post, $"/staff/{staffMember.Id}/activate", token: owner.AccessToken))
            .ReadAsync<StaffMemberResponse>();

        renamed.DisplayName.ShouldBe("Dr. Reyes");
        deactivated.IsActive.ShouldBeFalse();
        reactivated.IsActive.ShouldBeTrue();
    }

    [Fact]
    public async Task Staff_members_are_listed_by_name()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        await client.CreateStaffMemberAsync(owner.AccessToken, "Paolo");
        await client.CreateStaffMemberAsync(owner.AccessToken, "Ana");

        var list = await (await client.SendAsync(HttpMethod.Get, "/staff", token: owner.AccessToken)).ReadAsync<List<StaffMemberResponse>>();

        list.Select(staffMember => staffMember.DisplayName).ShouldBe(["Ana", "Paolo"]);
    }

    [Fact]
    [Trait("Rule", "TEN-005")]
    public async Task Another_businesss_staff_member_is_not_found()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var otherOwner = await client.RegisterAsync();
        var othersStaffMember = await client.CreateStaffMemberAsync(otherOwner.AccessToken);

        var response = await client.SendAsync(HttpMethod.Get, $"/staff/{othersStaffMember.Id}", token: owner.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.ProblemCodeAsync()).ShouldBe("Staff.NotFound");
    }

    private static async Task<StaffMemberResponse> AssignAsync(HttpClient client, string ownerToken, Guid staffMemberId, params Guid[] serviceIds)
    {
        var response = await client.SendAsync(HttpMethod.Put, $"/staff/{staffMemberId}/services", new { serviceIds }, ownerToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return await response.ReadAsync<StaffMemberResponse>();
    }
}
