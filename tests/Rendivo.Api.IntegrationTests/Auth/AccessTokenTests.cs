using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;

namespace Rendivo.Api.IntegrationTests.Auth;

/// <summary>
/// Which tokens the API accepts, and what each role may call. None of these reach a handler, so they need no
/// database: authentication and authorization run first.
/// </summary>
public sealed class AccessTokenTests : IAsyncDisposable
{
    private const string OwnerOnly = "/tenant/settings";
    private const string PlatformOnly = "/platform/tenants/any-clinic/suspend";

    private readonly RendivoApiFactory _factory = new(RendivoApiFactory.UnreachableDatabase);

    [Fact]
    [Trait("Rule", "AUTH-008")]
    public async Task A_request_without_a_token_must_sign_in()
    {
        using var client = _factory.CreateClient();

        var response = await client.SendAsync(HttpMethod.Get, OwnerOnly);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().ShouldStartWith("Bearer");
        (await response.ProblemCodeAsync()).ShouldBe("Auth.Unauthenticated");
    }

    public static TheoryData<string, string> RejectedTokens => new()
    {
        { "expired", TestTokens.Create(Guid.NewGuid(), "Owner", expiresAtUtc: DateTime.UtcNow.AddMinutes(-5)) },
        { "signed with another key", TestTokens.Create(Guid.NewGuid(), "Owner", signingKey: "another-signing-key-that-is-long-enough-0123") },
        { "unsigned", TestTokens.Create(Guid.NewGuid(), "Owner", signed: false) },
        { "for another audience", TestTokens.Create(Guid.NewGuid(), "Owner", audience: "another-api") },
        { "not a token", "not-a-token" },
    };

    [Theory]
    [Trait("Rule", "AUTH-008")]
    [MemberData(nameof(RejectedTokens))]
    public async Task Invalid_tokens_are_rejected(string kind, string token)
    {
        using var client = _factory.CreateClient();

        var response = await client.SendAsync(HttpMethod.Get, OwnerOnly, token: token);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, kind);
        (await response.ProblemCodeAsync()).ShouldBe("Auth.Unauthenticated");
    }

    [Theory]
    [InlineData("Staff")]
    [InlineData("Customer")]
    public async Task Only_owners_manage_tenant_settings(string role)
    {
        using var client = _factory.CreateClient();

        var response = await client.SendAsync(HttpMethod.Get, OwnerOnly, token: TestTokens.Create(Guid.NewGuid(), role));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.ProblemCodeAsync()).ShouldBe("Auth.Forbidden");
    }

    [Fact]
    [Trait("Rule", "TEN-005")]
    public async Task A_platform_admin_cannot_read_a_tenants_data()
    {
        using var client = _factory.CreateClient();

        var response = await client.SendAsync(HttpMethod.Get, OwnerOnly, token: TestTokens.Create(platformAdmin: true));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.ProblemCodeAsync()).ShouldBe("Auth.Forbidden");
    }

    [Theory]
    [InlineData("GET", "/services")]
    [InlineData("POST", "/staff")]
    [InlineData("PUT", "/staff/00000000-0000-0000-0000-000000000001/working-hours")]
    [InlineData("POST", "/staff/00000000-0000-0000-0000-000000000001/invitation")]
    public async Task Staff_cannot_use_owner_endpoints(string method, string path)
    {
        using var client = _factory.CreateClient();

        var response = await client.SendAsync(new HttpMethod(method), path, new { }, TestTokens.Create(Guid.NewGuid(), "Staff"));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("GET", "/staff/me")]
    [InlineData("GET", "/staff/00000000-0000-0000-0000-000000000001/time-off")]
    [InlineData("GET", "/staff/00000000-0000-0000-0000-000000000001/working-hours")]
    public async Task Customers_cannot_use_staff_endpoints(string method, string path)
    {
        using var client = _factory.CreateClient();

        var response = await client.SendAsync(new HttpMethod(method), path, token: TestTokens.Create(Guid.NewGuid(), "Customer"));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Only_platform_admins_suspend_tenants()
    {
        using var client = _factory.CreateClient();

        var response = await client.SendAsync(HttpMethod.Post, PlatformOnly, token: TestTokens.Create(Guid.NewGuid(), "Owner"));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.ProblemCodeAsync()).ShouldBe("Auth.Forbidden");
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();
}
