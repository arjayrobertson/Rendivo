using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;

namespace Rendivo.Api.IntegrationTests.Health;

public class HealthEndpointTests
{
    [Fact]
    public async Task Live_returns_healthy_without_a_database()
    {
        await using var factory = new RendivoApiFactory(RendivoApiFactory.UnreachableDatabase);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("Healthy");
    }

    [Fact]
    public async Task Ready_returns_unavailable_when_the_database_is_unreachable()
    {
        await using var factory = new RendivoApiFactory(RendivoApiFactory.UnreachableDatabase);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }
}

public class ReadinessWithDatabaseTests(SqlServerFixture sqlServer) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Ready_returns_healthy_when_the_database_is_reachable()
    {
        sqlServer.SkipIfUnavailable();
        await using var factory = new RendivoApiFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
