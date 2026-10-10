using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Catalog;

namespace Rendivo.Api.IntegrationTests.Catalog;

[Trait("Feature", "F-021")]
public class ServiceTests(SqlServerFixture sqlServer)
{
    [Fact]
    [Trait("Rule", "SVC-001")]
    public async Task An_owner_adds_a_service_and_reads_it_back()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();

        var response = await client.SendAsync(HttpMethod.Post, "/services", new
        {
            name = "  Teeth cleaning ",
            durationMinutes = 45,
            bufferMinutes = 15,
            price = 1_250.50m,
        }, owner.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = await response.ReadAsync<ServiceResponse>();
        created.ShouldBe(new ServiceResponse(created.Id, "Teeth cleaning", 45, 15, 1_250.50m, IsActive: true, Deposit: 0m));
        response.Headers.Location?.ToString().ShouldBe($"/services/{created.Id}");
        (await (await client.SendAsync(HttpMethod.Get, $"/services/{created.Id}", token: owner.AccessToken))
            .ReadAsync<ServiceResponse>()).ShouldBe(created);
    }

    [Fact]
    [Trait("Rule", "SVC-001")]
    public async Task Invalid_or_missing_values_are_reported_per_field()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();

        var invalid = await client.SendAsync(HttpMethod.Post, "/services", new
        {
            name = " ",
            durationMinutes = 0,
            bufferMinutes = -5,
            price = 10.005m,
        }, owner.AccessToken);
        var missing = await client.SendAsync(HttpMethod.Post, "/services", new { name = "Massage" }, owner.AccessToken);

        invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await invalid.ReadAsync<ValidationProblem>()).Errors.Keys
            .ShouldBe(["name", "durationMinutes", "bufferMinutes", "price"], ignoreOrder: true);
        (await missing.ReadAsync<ValidationProblem>()).Errors.Keys
            .ShouldBe(["durationMinutes", "bufferMinutes", "price"], ignoreOrder: true);
    }

    [Fact]
    public async Task An_owner_changes_a_service()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var service = await client.CreateServiceAsync(owner.AccessToken);

        var response = await client.SendAsync(HttpMethod.Put, $"/services/{service.Id}", new
        {
            name = "Deep cleaning",
            durationMinutes = 90,
            bufferMinutes = 0,
            price = 0m,
        }, owner.AccessToken);

        (await response.ReadAsync<ServiceResponse>())
            .ShouldBe(new ServiceResponse(service.Id, "Deep cleaning", 90, 0, 0m, IsActive: true, Deposit: 0m));
    }

    [Fact]
    [Trait("Rule", "SVC-004")]
    public async Task Services_are_deactivated_and_reactivated_never_deleted()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var service = await client.CreateServiceAsync(owner.AccessToken);

        var deactivated = await (await client.SendAsync(HttpMethod.Post, $"/services/{service.Id}/deactivate", token: owner.AccessToken))
            .ReadAsync<ServiceResponse>();
        var activeList = await (await client.SendAsync(HttpMethod.Get, "/services", token: owner.AccessToken))
            .ReadAsync<List<ServiceResponse>>();
        var fullList = await (await client.SendAsync(HttpMethod.Get, "/services?includeInactive=true", token: owner.AccessToken))
            .ReadAsync<List<ServiceResponse>>();
        var delete = await client.SendAsync(HttpMethod.Delete, $"/services/{service.Id}", token: owner.AccessToken);
        var reactivated = await (await client.SendAsync(HttpMethod.Post, $"/services/{service.Id}/activate", token: owner.AccessToken))
            .ReadAsync<ServiceResponse>();

        deactivated.IsActive.ShouldBeFalse();
        activeList.ShouldNotContain(listed => listed.Id == service.Id);
        fullList.ShouldContain(listed => listed.Id == service.Id && !listed.IsActive);
        delete.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
        reactivated.IsActive.ShouldBeTrue();
    }

    [Fact]
    public async Task Services_are_listed_by_name()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        await client.CreateServiceAsync(owner.AccessToken, "Whitening");
        await client.CreateServiceAsync(owner.AccessToken, "Braces consultation");
        await client.CreateServiceAsync(owner.AccessToken, "Cleaning");

        var list = await (await client.SendAsync(HttpMethod.Get, "/services", token: owner.AccessToken)).ReadAsync<List<ServiceResponse>>();

        list.Select(service => service.Name).ShouldBe(["Braces consultation", "Cleaning", "Whitening"]);
    }

    [Fact]
    [Trait("Rule", "TEN-005")]
    public async Task Another_businesss_service_is_not_found()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var ownerA = await client.RegisterAsync();
        var ownerB = await client.RegisterAsync();
        var serviceOfB = await client.CreateServiceAsync(ownerB.AccessToken);

        var read = await client.SendAsync(HttpMethod.Get, $"/services/{serviceOfB.Id}", token: ownerA.AccessToken);
        var change = await client.SendAsync(HttpMethod.Post, $"/services/{serviceOfB.Id}/deactivate", token: ownerA.AccessToken);

        read.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await read.ProblemCodeAsync()).ShouldBe("Service.NotFound");
        change.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await (await client.SendAsync(HttpMethod.Get, $"/services/{serviceOfB.Id}", token: ownerB.AccessToken))
            .ReadAsync<ServiceResponse>()).IsActive.ShouldBeTrue();
    }
}
