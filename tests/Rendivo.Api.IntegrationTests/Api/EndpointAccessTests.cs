using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Rendivo.Api.IntegrationTests.Infrastructure;

namespace Rendivo.Api.IntegrationTests.Api;

public sealed class EndpointAccessTests : IAsyncDisposable
{
    /// <summary>
    /// MapStaticAssets' fallback for wwwroot files added after the build. It only serves wwwroot, which is public,
    /// and endpoint conventions such as AllowAnonymous don't reach it.
    /// </summary>
    private const string StaticFileFallback = "{**path:file}";

    private readonly RendivoApiFactory _factory = new(RendivoApiFactory.UnreachableDatabase);

    /// <summary>
    /// Endpoints are public only on purpose: each one either requires authorization or is marked anonymous.
    /// Groups are never marked anonymous, because that would override authorization on endpoints added to them later.
    /// </summary>
    [Fact]
    public void Every_endpoint_states_who_may_call_it()
    {
        var endpoints = RouteEndpoints();

        var undeclared = endpoints
            .Where(endpoint => endpoint.RoutePattern.RawText != StaticFileFallback)
            .Where(endpoint => !endpoint.Metadata.OfType<IAllowAnonymous>().Any() && !endpoint.Metadata.OfType<IAuthorizeData>().Any())
            .Select(endpoint => endpoint.DisplayName)
            .ToList();

        endpoints.Count.ShouldBeGreaterThan(5);
        undeclared.ShouldBeEmpty();
    }

    /// <summary>
    /// Every endpoint that doesn't need sign-in is rate-limited (LIM-001, LIM-002), apart from health checks for probes,
    /// and the API's documentation and static files.
    /// </summary>
    [Fact]
    [Trait("Rule", "LIM-001")]
    [Trait("Rule", "LIM-002")]
    public void Every_anonymous_endpoint_is_rate_limited()
    {
        // Static files' routes, such as favicon.svg, have no leading slash. The payment provider's notifications are
        // signed instead, and may come many at once.
        string[] unlimited = ["health/", "openapi/", "scalar", "favicon.", "payments/webhook"];
        var endpoints = RouteEndpoints()
            .Where(endpoint => endpoint.RoutePattern.RawText != StaticFileFallback && endpoint.Metadata.OfType<IAllowAnonymous>().Any())
            .ToList();

        var notLimited = endpoints
            .Where(endpoint => !unlimited.Any(prefix => endpoint.RoutePattern.RawText!.TrimStart('/').StartsWith(prefix, StringComparison.Ordinal)))
            .Where(endpoint => endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>() is null)
            .Select(endpoint => endpoint.DisplayName ?? endpoint.RoutePattern.RawText)
            .ToList();

        endpoints.Count.ShouldBeGreaterThan(10);
        notLimited.ShouldBeEmpty();
        RouteEndpoints()
            .Single(endpoint => endpoint.RoutePattern.RawText == "/auth/sign-in")
            .Metadata.GetMetadata<EnableRateLimitingAttribute>()!.PolicyName.ShouldBe("accounts");
    }

    [Theory]
    [InlineData("/tenant/settings", "GET")]
    [InlineData("/tenant/settings", "PUT")]
    [InlineData("/auth/switch-tenant", "POST")]
    [InlineData("/platform/tenants/{slug}/suspend", "POST")]
    [InlineData("/platform/tenants/{slug}/reactivate", "POST")]
    [InlineData("/t/{slug}/my/appointments", "GET")]
    [InlineData("/t/{slug}/my/appointments", "POST")]
    [InlineData("/t/{slug}/my/email-verification", "POST")]
    public void Signed_in_endpoints_are_not_anonymous(string route, string method)
    {
        // A group's empty route ends the pattern with "/", which matches the same requests.
        var endpoint = RouteEndpoints().Single(candidate => candidate.RoutePattern.RawText?.TrimEnd('/') == route
            && candidate.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) == true);

        endpoint.Metadata.OfType<IAllowAnonymous>().ShouldBeEmpty();
        endpoint.Metadata.OfType<IAuthorizeData>().ShouldNotBeEmpty();
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private List<RouteEndpoint> RouteEndpoints() =>
        [.. _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()];
}
