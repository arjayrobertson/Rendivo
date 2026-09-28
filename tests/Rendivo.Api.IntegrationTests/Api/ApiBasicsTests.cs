using System.Net;
using System.Net.Http.Json;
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
