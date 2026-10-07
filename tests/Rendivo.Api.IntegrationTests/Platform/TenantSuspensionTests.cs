using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Tenants;
using Rendivo.Domain.Tenants;

namespace Rendivo.Api.IntegrationTests.Platform;

[Trait("Rule", "TEN-004")]
[Trait("Feature", "F-002")]
public class TenantSuspensionTests(SqlServerFixture sqlServer)
{
    [Fact]
    public async Task A_suspended_business_refuses_public_requests_and_keeps_its_data()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var slug = owner.Tenant!.Slug;
        var admin = await SignInAsPlatformAdminAsync(client);

        var suspend = await client.SendAsync(HttpMethod.Post, $"/platform/tenants/{slug}/suspend", token: admin);
        var publicPage = await client.GetAsync($"/t/{slug}", TestContext.Current.CancellationToken);
        var ownerSignIn = await client.SignInAsync(owner.User.Email, slug);
        var ownerSettings = await client.SendAsync(HttpMethod.Get, "/tenant/settings", token: ownerSignIn.AccessToken);

        suspend.StatusCode.ShouldBe(HttpStatusCode.OK);
        var status = await suspend.ReadAsync<TenantStatusResponse>();
        status.Status.ShouldBe(TenantStatus.Suspended);
        status.SuspendedAtUtc.ShouldNotBeNull().Kind.ShouldBe(DateTimeKind.Utc);
        publicPage.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await publicPage.ProblemCodeAsync()).ShouldBe("Tenant.Suspended");
        ownerSettings.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Reactivating_reopens_the_public_pages()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var slug = (await client.RegisterAsync()).Tenant!.Slug;
        var admin = await SignInAsPlatformAdminAsync(client);
        await client.SendAsync(HttpMethod.Post, $"/platform/tenants/{slug}/suspend", token: admin);

        var reactivate = await client.SendAsync(HttpMethod.Post, $"/platform/tenants/{slug}/reactivate", token: admin);
        var publicPage = await client.GetAsync($"/t/{slug}", TestContext.Current.CancellationToken);

        (await reactivate.ReadAsync<TenantStatusResponse>()).ShouldSatisfyAllConditions(
            status => status.Status.ShouldBe(TenantStatus.Active),
            status => status.SuspendedAtUtc.ShouldBeNull());
        publicPage.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Suspending_twice_keeps_the_first_suspension()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var slug = (await client.RegisterAsync()).Tenant!.Slug;
        var admin = await SignInAsPlatformAdminAsync(client);

        var first = await (await client.SendAsync(HttpMethod.Post, $"/platform/tenants/{slug}/suspend", token: admin)).ReadAsync<TenantStatusResponse>();
        var second = await (await client.SendAsync(HttpMethod.Post, $"/platform/tenants/{slug}/suspend", token: admin)).ReadAsync<TenantStatusResponse>();

        second.SuspendedAtUtc.ShouldBe(first.SuspendedAtUtc);
    }

    [Fact]
    public async Task Suspending_an_unknown_business_is_not_found()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var admin = await SignInAsPlatformAdminAsync(client);

        var response = await client.SendAsync(HttpMethod.Post, $"/platform/tenants/{TestApi.UniqueSlug()}/suspend", token: admin);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.ProblemCodeAsync()).ShouldBe("Tenant.NotFound");
    }

    private async Task<string> SignInAsPlatformAdminAsync(HttpClient client)
    {
        var email = TestApi.UniqueEmail("operator");
        await client.RegisterAsync(email: email);
        await sqlServer.MakePlatformAdminAsync(email);

        return (await client.SignInAsync(email)).AccessToken;
    }
}
