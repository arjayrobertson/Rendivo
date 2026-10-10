using System.Collections.Concurrent;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Infrastructure.Database;
using Testcontainers.MsSql;

[assembly: AssemblyFixture(typeof(Rendivo.Api.IntegrationTests.Infrastructure.SqlServerFixture))]

namespace Rendivo.Api.IntegrationTests.Infrastructure;

/// <summary>
/// One SQL Server for the whole test run: a Testcontainers container, or the server in the
/// <see cref="ServerVariable"/> connection string, such as LocalDB on a machine without Docker. Tests share one
/// migrated database and an API host on it, using unique slugs and emails; a test that needs its own database
/// gets one from <see cref="NewDatabase"/>. Without Docker or the variable, these tests are skipped locally; in CI,
/// where the <c>CI</c> variable is set, they fail instead.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    public const string ServerVariable = "RENDIVO_TEST_SQL_SERVER";

    private readonly ConcurrentBag<string> _databases = [];
    private MsSqlContainer? _container;
    private string? _server;
    private RendivoApiFactory? _api;

    public string? UnavailableReason { get; private set; }

    /// <summary>The shared database, with every migration applied.</summary>
    public string ConnectionString { get; private set; } = string.Empty;

    /// <summary>The API, hosted in memory against the shared database.</summary>
    public RendivoApiFactory Api => _api ?? throw new InvalidOperationException(UnavailableReason);

    public async ValueTask InitializeAsync()
    {
        var externalServer = Environment.GetEnvironmentVariable(ServerVariable);
        if (!string.IsNullOrWhiteSpace(externalServer))
        {
            _server = externalServer;
        }
        else
        {
            try
            {
                _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
                await _container.StartAsync();
                _server = _container.GetConnectionString();
            }
            catch (Exception ex) when (Environment.GetEnvironmentVariable("CI") is null)
            {
                UnavailableReason = $"SQL Server container could not start (is Docker running?): {ex.Message} "
                    + $"To use another SQL Server, such as LocalDB, set {ServerVariable}.";
                return;
            }
        }

        ConnectionString = NewDatabase("Shared");
        await using (var db = CreateDbContext(tenantId: null))
        {
            await db.Database.MigrateAsync();
        }

        _api = new RendivoApiFactory(ConnectionString);
        _api.Server.ShouldNotBeNull(); // Start the host now, not concurrently from parallel tests.
    }

    public void SkipIfUnavailable() => Assert.SkipWhen(UnavailableReason is not null, UnavailableReason ?? string.Empty);

    /// <summary>A connection string for a database that doesn't exist yet. It's dropped when the run ends.</summary>
    public string NewDatabase(string purpose)
    {
        var name = $"Rendivo_Tests_{purpose}_{Guid.NewGuid():N}";
        _databases.Add(name);

        return new SqlConnectionStringBuilder(_server) { InitialCatalog = name }.ConnectionString;
    }

    /// <summary>Creates a database with no migrations applied. It's dropped when the run ends.</summary>
    public async Task<string> CreateEmptyDatabaseAsync(string purpose)
    {
        var connectionString = NewDatabase(purpose);
        var name = new SqlConnectionStringBuilder(connectionString).InitialCatalog;

        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" }.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE [{name}]"; // The name is generated, never user input.
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        return connectionString;
    }

    /// <summary>
    /// A new database with every migration applied, dropped when the run ends. A test that hosts the API with other
    /// settings uses one: every host's background sender takes due outbox messages from its database, and would send
    /// other tests' emails.
    /// </summary>
    public async Task<string> CreateMigratedDatabaseAsync(string purpose)
    {
        var connectionString = NewDatabase(purpose);
        await using var db = new RendivoDbContext(
            new DbContextOptionsBuilder<RendivoDbContext>().UseSqlServer(connectionString).Options, new FixedTenantContext(null));
        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);

        return connectionString;
    }

    /// <summary>A database context on the shared database, acting in <paramref name="tenantId"/>.</summary>
    public RendivoDbContext CreateDbContext(Guid? tenantId) =>
        new(new DbContextOptionsBuilder<RendivoDbContext>().UseSqlServer(ConnectionString).Options, new FixedTenantContext(tenantId));

    public async ValueTask DisposeAsync()
    {
        if (_api is not null)
        {
            await _api.DisposeAsync();
        }

        if (_container is not null)
        {
            await _container.DisposeAsync(); // The databases go with it.
        }
        else if (_server is not null)
        {
            await DropDatabasesAsync(_server);
        }
    }

    private async Task DropDatabasesAsync(string server)
    {
        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(server) { InitialCatalog = "master" }.ConnectionString);
        await connection.OpenAsync();

        foreach (var database in _databases)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                IF DB_ID(@name) IS NOT NULL
                BEGIN
                    DECLARE @sql nvarchar(max) = N'ALTER DATABASE ' + QUOTENAME(@name) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; '
                        + N'DROP DATABASE ' + QUOTENAME(@name) + N';';
                    EXEC (@sql);
                END
                """;
            command.Parameters.AddWithValue("@name", database);
            await command.ExecuteNonQueryAsync();
        }
    }

    private sealed class FixedTenantContext(Guid? tenantId) : ITenantContext
    {
        public Guid? TenantId => tenantId;
    }
}
