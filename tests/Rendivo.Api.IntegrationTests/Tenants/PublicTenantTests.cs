using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Tenants;

namespace Rendivo.Api.IntegrationTests.Tenants;

[Trait("Feature", "F-003")]
public class PublicTenantTests(SqlServerFixture sqlServer)
{
    [Fact]
    [Trait("Rule", "AUTH-004")]
    public async Task A_public_url_identifies_the_business_by_its_slug()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var registered = await client.RegisterAsync();
        var slug = registered.Tenant!.Slug;

        var response = await client.GetAsync($"/t/{slug.ToUpperInvariant()}", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.ReadAsync<PublicTenantProfileResponse>())
            .ShouldBe(new PublicTenantProfileResponse(registered.Tenant.Name, slug, "Asia/Manila"));
    }

    [Fact]
    [Trait("Rule", "TEN-006")]
    public async Task An_unknown_slug_is_not_found()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();

        var response = await client.GetAsync($"/t/{TestApi.UniqueSlug()}", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.ProblemCodeAsync()).ShouldBe("Tenant.NotFound");
    }

    [Fact]
    [Trait("Rule", "AUTH-004")]
    public async Task The_slug_decides_the_tenant_even_with_a_token_for_another_one()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var other = await client.RegisterAsync();
        var target = await client.RegisterAsync();

        var response = await client.SendAsync(HttpMethod.Get, $"/t/{target.Tenant!.Slug}", token: other.AccessToken);

        (await response.ReadAsync<PublicTenantProfileResponse>()).Slug.ShouldBe(target.Tenant.Slug);
    }
}
