using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Rendivo.Application.Abstractions.Tenancy;

namespace Rendivo.Infrastructure.Database;

/// <summary>
/// Lets <c>dotnet ef migrations add</c> build the model without starting the API. Creating a migration doesn't
/// connect to a database; the API applies migrations at startup in Development.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<RendivoDbContext>
{
    public RendivoDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<RendivoDbContext>()
            .UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=Rendivo;Integrated Security=True;TrustServerCertificate=True")
            .Options;

        return new RendivoDbContext(options, new NoTenant());
    }

    private sealed class NoTenant : ITenantContext
    {
        public Guid? TenantId => null;
    }
}
