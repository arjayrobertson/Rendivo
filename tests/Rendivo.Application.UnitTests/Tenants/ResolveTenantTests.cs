using Rendivo.Application.Tenants;
using Rendivo.Application.UnitTests.Fakes;
using Rendivo.Domain.Common;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.UnitTests.Tenants;

public class ResolveTenantTests
{
    private readonly FakeDatabase _db = new();

    [Fact]
    [Trait("Rule", "AUTH-004")]
    public async Task A_slug_resolves_to_its_tenant_in_any_letter_case()
    {
        var tenant = _db.SeedTenant("smile-dental");

        (await Resolve("Smile-Dental")).Value.ShouldBe(tenant.Id);
    }

    [Theory]
    [Trait("Rule", "TEN-006")]
    [InlineData("no-such-clinic")]
    [InlineData("not a slug")]
    [InlineData("")]
    public async Task An_unknown_slug_is_not_found(string slug)
    {
        _db.SeedTenant("smile-dental");

        (await Resolve(slug)).Error.ShouldBe(TenantErrors.NotFound);
    }

    [Fact]
    [Trait("Rule", "TEN-004")]
    public async Task A_suspended_tenant_is_refused()
    {
        _db.SeedTenant("smile-dental").Suspend(DateTime.UtcNow);

        (await Resolve("smile-dental")).Error.ShouldBe(TenantErrors.Suspended);
    }

    private Task<Result<Guid>> Resolve(string slug) =>
        new ResolveTenantQueryHandler(_db).Handle(new ResolveTenantQuery(slug), TestContext.Current.CancellationToken);
}
