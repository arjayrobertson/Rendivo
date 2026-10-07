using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;

namespace Rendivo.Api.IntegrationTests.Health;

public class DevelopmentDatabaseMigrationTests(SqlServerFixture sqlServer)
{
    [Fact]
    public async Task Development_startup_creates_and_migrates_a_missing_database_so_ready_becomes_healthy()
    {
        sqlServer.SkipIfUnavailable();
        await using var factory = new RendivoApiFactory(sqlServer.NewDatabase("Development"), environment: "Development");
        using var client = factory.CreateClient();

        var status = await WaitForReadyAsync(client, TimeSpan.FromSeconds(60));

        status.ShouldBe(HttpStatusCode.OK);
    }

    private static async Task<HttpStatusCode> WaitForReadyAsync(HttpClient client, TimeSpan timeout)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var deadline = DateTime.UtcNow + timeout;
        HttpStatusCode status;

        do
        {
            status = (await client.GetAsync("/health/ready", cancellationToken)).StatusCode;
            if (status == HttpStatusCode.OK)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
        }
        while (DateTime.UtcNow < deadline);

        return status;
    }
}
