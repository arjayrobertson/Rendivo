using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Auth;
using Rendivo.Domain.Tenants;

namespace Rendivo.Api.IntegrationTests.Tenants;

public class RegisterTenantTests(SqlServerFixture sqlServer)
{
    [Fact]
    [Trait("Rule", "TEN-001")]
    [Trait("Feature", "F-001")]
    public async Task Registering_creates_the_business_and_signs_in_its_owner()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var slug = TestApi.UniqueSlug();
        var email = TestApi.UniqueEmail();

        var response = await client.SendAsync(HttpMethod.Post, "/tenants", new
        {
            businessName = "Smile Dental",
            slug,
            email,
            password = TestApi.Password,
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.Location?.ToString().ShouldBe($"/t/{slug}");
        var session = await response.ReadAsync<SessionResponse>();
        session.Tenant.ShouldNotBeNull();
        session.Tenant.Slug.ShouldBe(slug);
        session.Tenant.Name.ShouldBe("Smile Dental");
        session.Tenant.Role.ShouldBe(TenantRole.Owner);
        session.Memberships.ShouldHaveSingleItem().ShouldBe(session.Tenant);
        session.User.Email.ShouldBe(email);
        session.User.IsPlatformAdmin.ShouldBeFalse();
        TestApi.Claims(session.AccessToken)["tenant_id"].ShouldBe(session.Tenant.TenantId.ToString());
    }

    [Fact]
    [Trait("Rule", "TEN-002")]
    public async Task A_slug_belongs_to_one_business_only()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var taken = await client.RegisterAsync();

        var response = await client.SendAsync(HttpMethod.Post, "/tenants", new
        {
            businessName = "Copycat Clinic",
            slug = taken.Tenant!.Slug.ToUpperInvariant(),
            email = TestApi.UniqueEmail(),
            password = TestApi.Password,
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.ProblemCodeAsync()).ShouldBe("Tenant.SlugTaken");
    }

    [Fact]
    [Trait("Rule", "TEN-002")]
    [Trait("Rule", "CON-005")]
    public async Task Of_simultaneous_registrations_for_one_slug_exactly_one_succeeds()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var slug = TestApi.UniqueSlug();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => client.SendAsync(HttpMethod.Post, "/tenants", new
        {
            businessName = "Race Clinic",
            slug,
            email = TestApi.UniqueEmail(),
            password = TestApi.Password,
        })));

        responses.Count(response => response.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        foreach (var refused in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await refused.ProblemCodeAsync()).ShouldBe("Tenant.SlugTaken");
        }
    }

    [Fact]
    [Trait("Rule", "AUTH-001")]
    public async Task Simultaneous_registrations_with_one_new_email_create_one_account()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var email = TestApi.UniqueEmail();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => client.SendAsync(HttpMethod.Post, "/tenants", new
        {
            businessName = "Busy Owner Clinic",
            slug = TestApi.UniqueSlug(),
            email,
            password = TestApi.Password,
        })));

        // Requests that lose the race to create the account get a generic conflict and can retry.
        foreach (var refused in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await refused.ProblemCodeAsync()).ShouldBe("Conflict");
        }

        var session = await client.SignInAsync(email);
        session.Memberships.Count.ShouldBe(responses.Count(response => response.StatusCode == HttpStatusCode.Created));
    }

    [Fact]
    [Trait("Rule", "TEN-002")]
    public async Task Without_a_slug_one_is_made_from_the_business_name()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var name = $"Café Niño's {Guid.NewGuid():N}"[..24];

        var response = await client.SendAsync(HttpMethod.Post, "/tenants", new
        {
            businessName = name,
            email = TestApi.UniqueEmail(),
            password = TestApi.Password,
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var session = await response.ReadAsync<SessionResponse>();
        session.Tenant!.Slug.ShouldBe(Slug.FromName(name)!.Value);
        session.Tenant.Slug.ShouldStartWith("cafe-ninos-");
    }

    [Fact]
    [Trait("Rule", "AUTH-001")]
    public async Task An_account_can_own_several_businesses()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var email = TestApi.UniqueEmail();
        var first = await client.RegisterAsync(email: email);

        var second = await client.RegisterAsync(email: email.ToUpperInvariant());

        second.User.Id.ShouldBe(first.User.Id);
        second.Memberships.Select(membership => membership.Slug).ShouldBe([first.Tenant!.Slug, second.Tenant!.Slug]);
        second.Memberships.ShouldAllBe(membership => membership.Role == TenantRole.Owner);
    }

    [Fact]
    [Trait("Rule", "TEN-001")]
    public async Task An_existing_account_needs_its_password_to_add_a_business()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var email = TestApi.UniqueEmail();
        await client.RegisterAsync(email: email);
        var slug = TestApi.UniqueSlug();

        var response = await client.SendAsync(HttpMethod.Post, "/tenants", new
        {
            businessName = "Hijacked Clinic",
            slug,
            email,
            password = "not the password",
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await response.ProblemCodeAsync()).ShouldBe("Auth.InvalidCredentials");
        (await client.GetAsync($"/t/{slug}", TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Invalid_details_are_reported_per_field()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();

        var response = await client.SendAsync(HttpMethod.Post, "/tenants", new
        {
            businessName = "",
            slug = "Not A Slug",
            timeZoneId = "Singapore Standard Time",
            email = "not-an-email",
            password = "short",
        });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemCodeAsync()).ShouldBe("Validation");
        var problem = await response.ReadAsync<ValidationProblem>();
        problem.Errors.Keys.ShouldBe(["businessName", "slug", "timeZoneId", "email", "password"], ignoreOrder: true);
    }

    private sealed record ValidationProblem(Dictionary<string, string[]> Errors);
}
