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

public class ReadinessWithDatabaseTests(SqlServerFixture sqlServer)
{
    [Fact]
    public async Task Ready_returns_healthy_when_the_database_has_every_migration()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();

        var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Ready_returns_unavailable_while_the_database_is_missing_migrations()
    {
        sqlServer.SkipIfUnavailable();
        await using var factory = new RendivoApiFactory(await sqlServer.CreateEmptyDatabaseAsync("Unmigrated"));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }
}
