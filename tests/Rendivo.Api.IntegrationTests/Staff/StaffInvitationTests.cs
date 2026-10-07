using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Auth;
using Rendivo.Application.Staff;
using Rendivo.Domain.Tenants;

namespace Rendivo.Api.IntegrationTests.Staff;

[Trait("Rule", "AUTH-011")]
[Trait("Feature", "F-026")]
public class StaffInvitationTests(SqlServerFixture sqlServer)
{
    [Fact]
    public async Task A_staff_member_accepts_an_invitation_with_a_new_account()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);
        var email = TestApi.UniqueEmail("staff");

        var invitation = await client.InviteAsync(owner.AccessToken, staffMember.Id);
        var accepted = await client.AcceptInvitationAsync(owner.Tenant!.Slug, invitation.Code, email);

        accepted.StatusCode.ShouldBe(HttpStatusCode.OK, await accepted.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        invitation.ExpiresAtUtc.ShouldBe(DateTime.UtcNow.AddDays(7), TimeSpan.FromMinutes(1));
        var session = await accepted.ReadAsync<SessionResponse>();
        session.User.Email.ShouldBe(email);
        session.Tenant.ShouldBe(new MembershipResponse(owner.Tenant.TenantId, owner.Tenant.Slug, owner.Tenant.Name, TenantRole.Staff));
        var mine = await (await client.SendAsync(HttpMethod.Get, "/staff/me", token: session.AccessToken)).ReadAsync<StaffMemberResponse>();
        mine.Id.ShouldBe(staffMember.Id);
        mine.HasAccount.ShouldBeTrue();
    }

    [Fact]
    public async Task A_code_works_once()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);
        var invitation = await client.InviteAsync(owner.AccessToken, staffMember.Id);
        await client.AcceptInvitationAsync(owner.Tenant!.Slug, invitation.Code);

        var again = await client.AcceptInvitationAsync(owner.Tenant.Slug, invitation.Code);

        again.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await again.ProblemCodeAsync()).ShouldBe("Staff.InvitationInvalid");
    }

    [Fact]
    [Trait("Rule", "CON-006")]
    public async Task Of_simultaneous_acceptances_of_one_code_exactly_one_succeeds()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);
        var invitation = await client.InviteAsync(owner.AccessToken, staffMember.Id);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => client.AcceptInvitationAsync(owner.Tenant!.Slug, invitation.Code)));

        responses.Count(response => response.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        foreach (var refused in responses.Where(response => response.StatusCode != HttpStatusCode.OK))
        {
            (await refused.ProblemCodeAsync()).ShouldBe("Staff.InvitationInvalid");
        }
    }

    [Fact]
    public async Task A_new_invitation_replaces_an_unused_one()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);
        var first = await client.InviteAsync(owner.AccessToken, staffMember.Id);
        var second = await client.InviteAsync(owner.AccessToken, staffMember.Id);

        var withFirst = await client.AcceptInvitationAsync(owner.Tenant!.Slug, first.Code);
        var withSecond = await client.AcceptInvitationAsync(owner.Tenant.Slug, second.Code);

        withFirst.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        withSecond.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    [Trait("Rule", "TEN-005")]
    public async Task A_code_only_works_at_its_own_business()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var otherOwner = await client.RegisterAsync();
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);
        var invitation = await client.InviteAsync(owner.AccessToken, staffMember.Id);

        var elsewhere = await client.AcceptInvitationAsync(otherOwner.Tenant!.Slug, invitation.Code);
        var madeUp = await client.AcceptInvitationAsync(owner.Tenant!.Slug, "not-a-real-code");

        foreach (var response in new[] { elsewhere, madeUp })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            (await response.ProblemCodeAsync()).ShouldBe("Staff.InvitationInvalid");
        }
    }

    [Fact]
    [Trait("Rule", "AUTH-001")]
    public async Task An_existing_account_joins_with_its_password()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var otherBusiness = await client.RegisterAsync();
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);
        var invitation = await client.InviteAsync(owner.AccessToken, staffMember.Id);

        var wrongPassword = await client.AcceptInvitationAsync(owner.Tenant!.Slug, invitation.Code, otherBusiness.User.Email, "not the password");
        var rightPassword = await client.AcceptInvitationAsync(owner.Tenant.Slug, invitation.Code, otherBusiness.User.Email);

        wrongPassword.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await wrongPassword.ProblemCodeAsync()).ShouldBe("Auth.InvalidCredentials");
        var session = await rightPassword.ReadAsync<SessionResponse>();
        session.User.Id.ShouldBe(otherBusiness.User.Id);
        session.Memberships.Select(membership => (membership.Slug, membership.Role))
            .ShouldBe([(otherBusiness.Tenant!.Slug, TenantRole.Owner), (owner.Tenant.Slug, TenantRole.Staff)]);
    }

    [Fact]
    public async Task An_owner_who_also_works_as_staff_keeps_the_owner_role()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var ownersProfile = await client.CreateStaffMemberAsync(owner.AccessToken, "The owner");
        var invitation = await client.InviteAsync(owner.AccessToken, ownersProfile.Id);

        var accepted = await client.AcceptInvitationAsync(owner.Tenant!.Slug, invitation.Code, owner.User.Email);

        var session = await accepted.ReadAsync<SessionResponse>();
        session.Tenant!.Role.ShouldBe(TenantRole.Owner);
        (await (await client.SendAsync(HttpMethod.Get, "/staff/me", token: session.AccessToken)).ReadAsync<StaffMemberResponse>())
            .Id.ShouldBe(ownersProfile.Id);
    }

    [Fact]
    public async Task An_account_is_one_staff_member_per_business()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var email = TestApi.UniqueEmail("staff");
        var first = await client.CreateStaffMemberAsync(owner.AccessToken);
        var second = await client.CreateStaffMemberAsync(owner.AccessToken);
        await client.AcceptInvitationAsync(owner.Tenant!.Slug, (await client.InviteAsync(owner.AccessToken, first.Id)).Code, email);

        var response = await client.AcceptInvitationAsync(owner.Tenant.Slug, (await client.InviteAsync(owner.AccessToken, second.Id)).Code, email);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.ProblemCodeAsync()).ShouldBe("Staff.AccountInUse");
    }

    [Fact]
    public async Task A_staff_member_with_an_account_isnt_invited_again()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var (staffMember, _) = await client.CreateSignedInStaffMemberAsync(owner);

        var response = await client.SendAsync(HttpMethod.Post, $"/staff/{staffMember.Id}/invitation", token: owner.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.ProblemCodeAsync()).ShouldBe("Staff.AlreadyHasAccount");
    }
}
