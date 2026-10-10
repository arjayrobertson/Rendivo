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
        ["IX_VerificationCodes_UserId_CreatedAtUtc"] = "Account codes are found by account, which isn't tenant-owned (AUTH-013).",
        ["IX_VerificationCodes_Email_CreatedAtUtc"] = "The send limit counts codes sent to an email by every business (GST-010).",
        ["IX_VerificationCodes_RequestedFromIp_CreatedAtUtc"] = "The send limit counts codes requested from an IP address at every business (GST-010).",
        ["IX_Customers_Email"] = "Linking an account finds the businesses with a customer with its email (GST-011).",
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

    [Fact]
    [Trait("Rule", "TEN-005")]
    public void References_between_tenant_owned_records_include_TenantId()
    {
        using var db = CreateDbContext();
        var references = db.Model.GetEntityTypes()
            .SelectMany(entityType => entityType.GetForeignKeys())
            .Where(foreignKey => foreignKey.DeclaringEntityType.ClrType.IsAssignableTo(typeof(ITenantOwned))
                && foreignKey.PrincipalEntityType.ClrType.IsAssignableTo(typeof(ITenantOwned)))
            .ToList();

        references.ShouldNotBeEmpty();
        foreach (var reference in references)
        {
            reference.Properties[0].Name.ShouldBe(
                nameof(ITenantOwned.TenantId),
                $"{reference.DeclaringEntityType.DisplayName()} must point at {reference.PrincipalEntityType.DisplayName()} with its TenantId.");
            reference.PrincipalKey.Properties[0].Name.ShouldBe(nameof(ITenantOwned.TenantId));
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
