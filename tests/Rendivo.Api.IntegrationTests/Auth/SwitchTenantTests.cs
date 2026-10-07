using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Auth;

namespace Rendivo.Api.IntegrationTests.Auth;

[Trait("Rule", "AUTH-003")]
[Trait("Feature", "F-011")]
public class SwitchTenantTests(SqlServerFixture sqlServer)
{
    [Fact]
    public async Task Switching_returns_a_new_token_for_the_other_business()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var email = TestApi.UniqueEmail();
        var first = await client.RegisterAsync(email: email);
        var second = await client.RegisterAsync(email: email);
        var signedIn = await client.SignInAsync(email, tenantSlug: first.Tenant!.Slug);

        var response = await client.SendAsync(
            HttpMethod.Post, "/auth/switch-tenant", new { tenantSlug = second.Tenant!.Slug }, signedIn.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var switched = await response.ReadAsync<SessionResponse>();
        switched.Tenant!.TenantId.ShouldBe(second.Tenant.TenantId);
        switched.AccessToken.ShouldNotBe(signedIn.AccessToken);
        TestApi.Claims(switched.AccessToken)["tenant_id"].ShouldBe(second.Tenant.TenantId.ToString());

        // The new token acts in the other business.
        var settings = await client.SendAsync(HttpMethod.Get, "/tenant/settings", token: switched.AccessToken);
        (await settings.ReadAsync<Application.Tenants.TenantSettingsResponse>()).Slug.ShouldBe(second.Tenant.Slug);
    }

    [Fact]
    public async Task Switching_to_a_business_you_dont_belong_to_is_refused()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var mine = await client.RegisterAsync();
        var theirs = await client.RegisterAsync();

        var response = await client.SendAsync(
            HttpMethod.Post, "/auth/switch-tenant", new { tenantSlug = theirs.Tenant!.Slug }, mine.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.ProblemCodeAsync()).ShouldBe("Auth.NotAMember");
    }

    [Fact]
    public async Task Switching_needs_a_signed_in_user()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();

        var response = await client.SendAsync(HttpMethod.Post, "/auth/switch-tenant", new { tenantSlug = "any-clinic" });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await response.ProblemCodeAsync()).ShouldBe("Auth.Unauthenticated");
    }
}
