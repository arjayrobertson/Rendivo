using Microsoft.EntityFrameworkCore;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Domain.Common;
using Rendivo.Infrastructure.Database;

namespace Rendivo.Api.IntegrationTests.Database;

/// <summary>Checks of the EF Core model. They don't connect to a database.</summary>
public class ModelTests
{
    /// <summary>Indexes on tenant-owned tables that deliberately don't start with TenantId, with the reason.</summary>
    private static readonly Dictionary<string, string> CrossTenantIndexes = new()
    {
        ["IX_TenantMemberships_UserId"] = "Sign-in finds one user's memberships across tenants (AUTH-003).",
    };

    [Fact]
    public void Every_model_change_has_a_migration()
    {
        using var db = CreateDbContext();

        db.Database.HasPendingModelChanges().ShouldBeFalse(
            "The model has changes without a migration. Run: dotnet ef migrations add <Name> "
            + "--project src/Rendivo.Infrastructure --startup-project src/Rendivo.Infrastructure --output-dir Database/Migrations");
    }

    [Fact]
    [Trait("Rule", "TEN-003")]
    public void Every_tenant_owned_entity_is_filtered_by_tenant_and_its_indexes_start_with_TenantId()
    {
        using var db = CreateDbContext();
        var tenantOwned = db.Model.GetEntityTypes()
            .Where(entityType => entityType.ClrType.IsAssignableTo(typeof(ITenantOwned)))
            .ToList();

        tenantOwned.ShouldNotBeEmpty();
        foreach (var entityType in tenantOwned)
        {
            entityType.FindDeclaredQueryFilter(RendivoDbContext.TenantFilter)
                .ShouldNotBeNull($"{entityType.DisplayName()} has no tenant query filter.");

            foreach (var index in entityType.GetIndexes().Where(index => !CrossTenantIndexes.ContainsKey(index.GetDatabaseName()!)))
            {
                index.Properties[0].Name.ShouldBe(
                    nameof(ITenantOwned.TenantId),
                    $"Index {index.GetDatabaseName()} on {entityType.DisplayName()} must start with TenantId.");
            }
        }
    }

    private static RendivoDbContext CreateDbContext() =>
        new(
            new DbContextOptionsBuilder<RendivoDbContext>().UseSqlServer("Server=unused;Database=unused").Options,
            new NoTenant());

    private sealed class NoTenant : ITenantContext
    {
        public Guid? TenantId => null;
    }
}
