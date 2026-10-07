using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Rendivo.Api.IntegrationTests.Infrastructure;

namespace Rendivo.Api.IntegrationTests.Api;

public sealed class ApiBasicsTests : IAsyncDisposable
{
    private readonly RendivoApiFactory _factory = new(RendivoApiFactory.UnreachableDatabase);

    [Fact]
    public async Task Unknown_route_returns_problem_details()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/does-not-exist", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken);
        problem.ShouldNotBeNull();
        problem.Status.ShouldBe(404);
        problem.Instance.ShouldBe("GET /does-not-exist");
        problem.Extensions["code"]?.ToString().ShouldBe("NotFound");
    }

    [Fact]
    public async Task A_malformed_body_is_a_bad_request_not_a_server_error()
    {
        using var client = _factory.CreateClient();
        using var body = new StringContent("{\"businessName\": ", Encoding.UTF8, "application/json");

        var response = await client.PostAsync("/tenants", body, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemCodeAsync()).ShouldBe("BadRequest");
    }

    [Fact]
    public async Task OpenApi_document_is_served()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("Rendivo API");
    }

    [Fact]
    public async Task OpenApi_document_describes_the_bearer_token_on_signed_in_endpoints_only()
    {
        using var client = _factory.CreateClient();

        using var document = JsonDocument.Parse(
            await client.GetStringAsync("/openapi/v1.json", TestContext.Current.CancellationToken));
        var root = document.RootElement;
        var paths = root.GetProperty("paths");

        root.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer")
            .GetProperty("scheme").GetString().ShouldBe("bearer");
        paths.GetProperty("/tenant/settings").GetProperty("get").GetProperty("security")[0]
            .TryGetProperty("Bearer", out _).ShouldBeTrue();
        paths.GetProperty("/auth/sign-in").GetProperty("post").TryGetProperty("security", out _).ShouldBeFalse();
        paths.GetProperty("/t/{slug}").GetProperty("get").GetProperty("parameters").EnumerateArray()
            .Select(parameter => parameter.GetProperty("name").GetString())
            .ShouldContain("slug");
    }

    [Fact]
    public async Task Scalar_reference_and_favicon_are_served()
    {
        using var client = _factory.CreateClient();

        var scalar = await client.GetAsync("/scalar", TestContext.Current.CancellationToken);
        var favicon = await client.GetAsync("/favicon.svg", TestContext.Current.CancellationToken);

        scalar.StatusCode.ShouldBe(HttpStatusCode.OK);
        favicon.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();
}
