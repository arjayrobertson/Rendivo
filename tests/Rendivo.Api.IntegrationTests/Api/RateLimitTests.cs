using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;

namespace Rendivo.Api.IntegrationTests.Api;

/// <summary>Requests to endpoints that don't need sign-in are limited per client IP address (F-061).</summary>
public sealed class RateLimitTests(SqlServerFixture sqlServer) : IAsyncLifetime
{
    private const int PublicLimit = 4;
    private const int AccountsLimit = 2;

    private RendivoApiFactory? _api;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private RendivoApiFactory Api => _api!;

    public async ValueTask InitializeAsync()
    {
        if (sqlServer.UnavailableReason is not null)
        {
            return;
        }

        // Its own database, so its background sender doesn't take other tests' messages.
        _api = new RendivoApiFactory(
            await sqlServer.CreateMigratedDatabaseAsync("RateLimits"),
            settings: new Dictionary<string, string>
            {
                ["RateLimiting:Public:PermitLimit"] = $"{PublicLimit}",
                ["RateLimiting:Accounts:PermitLimit"] = $"{AccountsLimit}",
            });
    }

    public async ValueTask DisposeAsync()
    {
        if (_api is not null)
        {
            await _api.DisposeAsync();
        }
    }

    [Fact]
    [Trait("Rule", "LIM-001")]
    [Trait("Rule", "LIM-003")]
    [Trait("Feature", "F-061")]
    public async Task Public_endpoints_are_limited_per_client_address()
    {
        sqlServer.SkipIfUnavailable();
        using var client = Api.CreateClient();
        var owner = await client.RegisterAsync();
        var ip = TestClientAddress.NewAddress();

        // Different public endpoints share one limit.
        string[] paths = [$"/t/{owner.Tenant!.Slug}", $"/t/{owner.Tenant.Slug}/services", $"/t/{owner.Tenant.Slug}/staff"];
        for (var i = 0; i < PublicLimit; i++)
        {
            (await client.SendAsync(HttpMethod.Get, paths[i % paths.Length], clientIp: ip)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var refused = await client.SendAsync(HttpMethod.Get, $"/t/{owner.Tenant.Slug}", clientIp: ip);

        refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await refused.ProblemCodeAsync()).ShouldBe("RateLimited");
        refused.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldNotBeNull().ShouldBeInRange(TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(1));

        // Another address isn't affected, and neither are health checks or signed-in endpoints from this one.
        (await client.SendAsync(HttpMethod.Get, $"/t/{owner.Tenant.Slug}")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.SendAsync(HttpMethod.Get, "/health/live", clientIp: ip)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.SendAsync(HttpMethod.Get, "/tenant/settings", token: owner.AccessToken, clientIp: ip)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    [Trait("Rule", "LIM-002")]
    public async Task Signing_in_is_limited_separately_and_more_tightly()
    {
        sqlServer.SkipIfUnavailable();
        using var client = Api.CreateClient();
        var owner = await client.RegisterAsync();
        var ip = TestClientAddress.NewAddress();

        for (var i = 0; i < AccountsLimit; i++)
        {
            (await SignInAsync(client, owner.User.Email, "wrong password", ip)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        // Even the right password is refused now, so guessing can't go on.
        var refused = await SignInAsync(client, owner.User.Email, TestApi.Password, ip);
        refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await refused.ProblemCodeAsync()).ShouldBe("RateLimited");

        // The public endpoints' limit is counted apart.
        (await client.SendAsync(HttpMethod.Get, $"/t/{owner.Tenant!.Slug}", clientIp: ip)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    [Trait("Rule", "LIM-002")]
    [Trait("Rule", "LIM-003")]
    public async Task Creating_accounts_shares_the_limit_and_a_refused_request_does_nothing()
    {
        sqlServer.SkipIfUnavailable();
        using var client = Api.CreateClient();
        var ip = TestClientAddress.NewAddress();

        (await SignInAsync(client, TestApi.UniqueEmail(), "wrong password", ip)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RegisterAsync(client, TestApi.UniqueSlug(), ip)).StatusCode.ShouldBe(HttpStatusCode.Created);

        var slug = TestApi.UniqueSlug();
        var refused = await RegisterAsync(client, slug, ip);

        refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await client.SendAsync(HttpMethod.Get, $"/t/{slug}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    [Trait("Rule", "LIM-001")]
    public async Task Behind_a_proxy_limits_count_per_forwarded_client_address()
    {
        sqlServer.SkipIfUnavailable();
        await using var behindProxy = new RendivoApiFactory(
            await sqlServer.CreateMigratedDatabaseAsync("BehindProxy"),
            settings: new Dictionary<string, string>
            {
                ["RateLimiting:Public:PermitLimit"] = $"{PublicLimit}",
                ["ForwardedHeaders:Enabled"] = "true",
            });
        using var client = behindProxy.CreateClient();
        var owner = await client.RegisterAsync();

        // Every request reaches the API from a different proxy, as the test host gives each its own address.
        for (var i = 0; i < PublicLimit; i++)
        {
            (await ThroughProxyAsync(client, owner.Tenant!.Slug, "203.0.113.7")).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await ThroughProxyAsync(client, owner.Tenant!.Slug, "203.0.113.7")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await ThroughProxyAsync(client, owner.Tenant.Slug, "203.0.113.8")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static Task<HttpResponseMessage> ThroughProxyAsync(HttpClient client, string slug, string clientAddress)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/t/{slug}");
        request.Headers.Add("X-Forwarded-For", clientAddress);
        return client.SendAsync(request, CancellationToken);
    }

    private static Task<HttpResponseMessage> SignInAsync(HttpClient client, string email, string password, string ip) =>
        client.SendAsync(HttpMethod.Post, "/auth/sign-in", new { email, password }, clientIp: ip);

    private static Task<HttpResponseMessage> RegisterAsync(HttpClient client, string slug, string ip) =>
        client.SendAsync(HttpMethod.Post, "/tenants", new
        {
            businessName = $"Clinic {slug}",
            slug,
            email = TestApi.UniqueEmail(),
            password = TestApi.Password,
        }, clientIp: ip);
}
