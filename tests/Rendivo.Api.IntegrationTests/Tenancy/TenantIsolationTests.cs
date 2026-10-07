using Microsoft.EntityFrameworkCore;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Domain.Tenants;
using Rendivo.Infrastructure.Database;

namespace Rendivo.Api.IntegrationTests.Tenancy;

/// <summary>Tenant isolation in the database layer, below the API.</summary>
public class TenantIsolationTests(SqlServerFixture sqlServer)
{
    [Fact]
    [Trait("Rule", "TEN-003")]
    public async Task Queries_only_see_the_current_tenants_records()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var a = await client.RegisterAsync();
        var b = await client.RegisterAsync();
        var both = new[] { a.Tenant!.TenantId, b.Tenant!.TenantId };

        await using var inA = sqlServer.CreateDbContext(a.Tenant.TenantId);
        await using var inNoTenant = sqlServer.CreateDbContext(tenantId: null);

        var seenInA = await inA.TenantMemberships.Where(m => both.Contains(m.TenantId)).ToListAsync(TestContext.Current.CancellationToken);
        var seenWithoutTenant = await inNoTenant.TenantMemberships.Where(m => both.Contains(m.TenantId)).ToListAsync(TestContext.Current.CancellationToken);
        var seenAcrossTenants = await inA.TenantMemberships.IgnoreQueryFilters([RendivoDbContext.TenantFilter])
            .Where(m => both.Contains(m.TenantId)).ToListAsync(TestContext.Current.CancellationToken);

        seenInA.ShouldHaveSingleItem().TenantId.ShouldBe(a.Tenant.TenantId);
        seenWithoutTenant.ShouldBeEmpty();
        seenAcrossTenants.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("Rule", "TEN-005")]
    public async Task Saving_a_record_of_another_tenant_is_refused()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var a = await client.RegisterAsync();
        var b = await client.RegisterAsync();
        await using var inA = sqlServer.CreateDbContext(a.Tenant!.TenantId);

        inA.TenantMemberships.Add(TenantMembership.Create(b.Tenant!.TenantId, a.User.Id, TenantRole.Owner, DateTime.UtcNow));
        var save = () => inA.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await save.ShouldThrowAsync<InvalidOperationException>()).Message.ShouldContain("TEN-005");
    }

    [Fact]
    [Trait("Rule", "TIME-001")]
    public async Task Instants_are_read_back_as_UTC()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var a = await client.RegisterAsync();
        await using var db = sqlServer.CreateDbContext(a.Tenant!.TenantId);

        var tenant = await db.Tenants.SingleAsync(t => t.Id == a.Tenant.TenantId, TestContext.Current.CancellationToken);
        tenant.Suspend(DateTime.UtcNow);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await using var rereader = sqlServer.CreateDbContext(a.Tenant.TenantId);
        var reread = await rereader.Tenants.SingleAsync(t => t.Id == a.Tenant.TenantId, TestContext.Current.CancellationToken);
        var membership = await rereader.TenantMemberships.SingleAsync(TestContext.Current.CancellationToken);

        reread.CreatedAtUtc.Kind.ShouldBe(DateTimeKind.Utc);
        reread.SuspendedAtUtc.ShouldNotBeNull().Kind.ShouldBe(DateTimeKind.Utc);
        membership.CreatedAtUtc.Kind.ShouldBe(DateTimeKind.Utc);
    }
}
