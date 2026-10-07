using Rendivo.Application.Auth;
using Rendivo.Application.UnitTests.Fakes;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.UnitTests.Auth;

[Trait("Rule", "AUTH-003")]
public class SwitchTenantTests
{
    private static readonly DateTime Now = new(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly FakeDatabase _db = new();
    private readonly FakeAccessTokenIssuer _tokens = new();

    [Fact]
    public async Task Switching_issues_a_token_for_the_chosen_tenant()
    {
        var user = _db.SeedUser("owner@example.com", "correct horse");
        var first = _db.SeedTenant("first-clinic");
        var second = _db.SeedTenant("second-clinic");
        _db.SeedMembership(first, user, TenantRole.Owner, Now);
        _db.SeedMembership(second, user, TenantRole.Staff, Now.AddDays(1));

        var session = (await Switch(user.Id, "second-clinic")).Value;

        session.Tenant!.TenantId.ShouldBe(second.Id);
        session.Tenant.Role.ShouldBe(TenantRole.Staff);
        _tokens.LastSubject!.TenantId.ShouldBe(second.Id);
    }

    [Fact]
    public async Task Switching_to_a_tenant_the_user_isnt_a_member_of_is_refused()
    {
        var user = _db.SeedUser("owner@example.com", "correct horse");
        _db.SeedTenant("their-clinic");

        var result = await Switch(user.Id, "their-clinic");

        result.Error.ShouldBe(AuthErrors.NotAMember);
        _tokens.LastSubject.ShouldBeNull();
    }

    [Fact]
    public async Task A_request_without_a_known_user_must_sign_in_again()
    {
        (await Switch(userId: null, "any-clinic")).Error.ShouldBe(AuthErrors.Unauthenticated);
        (await Switch(Guid.NewGuid(), "any-clinic")).Error.ShouldBe(AuthErrors.Unauthenticated);
    }

    private Task<Domain.Common.Result<SessionResponse>> Switch(Guid? userId, string tenantSlug)
    {
        var handler = new SwitchTenantCommandHandler(new FakeCurrentUser(userId), _db, new SessionIssuer(_db, _db, _tokens));
        return handler.Handle(new SwitchTenantCommand(tenantSlug), TestContext.Current.CancellationToken);
    }
}
