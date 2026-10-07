using System.Net;
using Microsoft.EntityFrameworkCore;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Domain.Tenants;

namespace Rendivo.Api.IntegrationTests.Auth;

[Trait("Feature", "F-010")]
public class SignInTests(SqlServerFixture sqlServer)
{
    [Fact]
    [Trait("Rule", "AUTH-002")]
    public async Task The_token_names_one_tenant_and_the_users_role_in_it()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var email = TestApi.UniqueEmail();
        var registered = await client.RegisterAsync(email: email);

        var session = await client.SignInAsync(email);

        var claims = TestApi.Claims(session.AccessToken);
        claims["sub"].ShouldBe(registered.User.Id.ToString());
        claims["tenant_id"].ShouldBe(registered.Tenant!.TenantId.ToString());
        claims["role"].ShouldBe("Owner");
        claims.ShouldNotContainKey("platform_admin");
        session.ExpiresAtUtc.ShouldBe(DateTime.UtcNow.AddHours(1), TimeSpan.FromMinutes(1));
    }

    [Fact]
    [Trait("Rule", "AUTH-002")]
    public async Task Without_a_tenant_the_token_names_the_oldest_membership()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var email = TestApi.UniqueEmail();
        var first = await client.RegisterAsync(email: email);
        var second = await client.RegisterAsync(email: email);

        var withoutTenant = await client.SignInAsync(email);
        var withTenant = await client.SignInAsync(email, tenantSlug: second.Tenant!.Slug);

        withoutTenant.Tenant!.Slug.ShouldBe(first.Tenant!.Slug);
        withTenant.Tenant!.Slug.ShouldBe(second.Tenant.Slug);
        TestApi.Claims(withTenant.AccessToken)["tenant_id"].ShouldBe(second.Tenant.TenantId.ToString());
    }

    [Fact]
    [Trait("Rule", "AUTH-002")]
    public async Task A_platform_admin_without_memberships_gets_a_token_that_names_no_tenant()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var email = TestApi.UniqueEmail("operator");
        var registered = await client.RegisterAsync(email: email);
        await sqlServer.MakePlatformAdminAsync(email);
        await using (var db = sqlServer.CreateDbContext(registered.Tenant!.TenantId))
        {
            await db.TenantMemberships.Where(membership => membership.UserId == registered.User.Id)
                .ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        }

        var session = await client.SignInAsync(email);

        session.Tenant.ShouldBeNull();
        session.Memberships.ShouldBeEmpty();
        session.User.IsPlatformAdmin.ShouldBeTrue();
        var claims = TestApi.Claims(session.AccessToken);
        claims.ShouldNotContainKey("tenant_id");
        claims.ShouldNotContainKey("role");
        claims["platform_admin"].ShouldBe("true");
    }

    [Fact]
    [Trait("Rule", "AUTH-006")]
    public async Task Emails_are_compared_after_trimming_and_lowercasing()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var email = TestApi.UniqueEmail();
        var registered = await client.RegisterAsync(email: $"  {email.ToUpperInvariant()} ");

        var session = await client.SignInAsync($" {email.ToUpperInvariant()}");

        registered.User.Email.ShouldBe(email);
        session.User.Id.ShouldBe(registered.User.Id);
    }

    [Fact]
    [Trait("Rule", "AUTH-007")]
    public async Task A_wrong_password_and_an_unknown_email_get_the_same_answer()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var email = TestApi.UniqueEmail();
        await client.RegisterAsync(email: email);

        var wrongPassword = await client.SendAsync(HttpMethod.Post, "/auth/sign-in", new { email, password = "not the password" });
        var unknownEmail = await client.SendAsync(HttpMethod.Post, "/auth/sign-in", new { email = TestApi.UniqueEmail(), password = TestApi.Password });

        foreach (var response in new[] { wrongPassword, unknownEmail })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await response.ProblemCodeAsync()).ShouldBe("Auth.InvalidCredentials");
        }
    }

    [Fact]
    [Trait("Rule", "AUTH-003")]
    public async Task Signing_in_to_a_business_needs_a_membership_there()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var email = TestApi.UniqueEmail();
        await client.RegisterAsync(email: email);
        var someoneElses = await client.RegisterAsync();

        var notMember = await client.SendAsync(HttpMethod.Post, "/auth/sign-in", new { email, password = TestApi.Password, tenantSlug = someoneElses.Tenant!.Slug });
        var unknown = await client.SendAsync(HttpMethod.Post, "/auth/sign-in", new { email, password = TestApi.Password, tenantSlug = TestApi.UniqueSlug() });

        notMember.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await notMember.ProblemCodeAsync()).ShouldBe("Auth.NotAMember");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await unknown.ProblemCodeAsync()).ShouldBe("Tenant.NotFound");
    }

    [Fact]
    [Trait("Rule", "TIME-001")]
    public async Task Instants_are_returned_in_UTC()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var email = TestApi.UniqueEmail();
        await client.RegisterAsync(email: email);

        var response = await client.SendAsync(HttpMethod.Post, "/auth/sign-in", new { email, password = TestApi.Password });

        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
            .ShouldMatch("\"expiresAtUtc\":\"\\d{4}-\\d{2}-\\d{2}T\\d{2}:\\d{2}:\\d{2}Z\"");
    }
}
