using System.Net;
using Microsoft.Data.SqlClient;
using Rendivo.Api.IntegrationTests.Infrastructure;

namespace Rendivo.Api.IntegrationTests.Health;

public class DevelopmentDatabaseCreationTests(SqlServerFixture sqlServer) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Development_startup_creates_a_missing_database_so_ready_becomes_healthy()
    {
        sqlServer.SkipIfUnavailable();
        var connectionString = new SqlConnectionStringBuilder(sqlServer.ConnectionString)
        {
            InitialCatalog = $"Rendivo_{Guid.NewGuid():N}",
        }.ConnectionString;

        await using var factory = new RendivoApiFactory(connectionString, environment: "Development");
        using var client = factory.CreateClient();

        var status = await WaitForReadyAsync(client, TimeSpan.FromSeconds(30));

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
