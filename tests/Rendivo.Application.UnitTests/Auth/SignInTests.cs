using Rendivo.Application.Auth;
using Rendivo.Application.UnitTests.Fakes;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.UnitTests.Auth;

public class SignInTests
{
    private static readonly DateTime Earlier = new(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Later = Earlier.AddDays(1);

    private readonly FakeDatabase _db = new();
    private readonly FakePasswordHasher _hasher = new();
    private readonly FakeAccessTokenIssuer _tokens = new();

    [Fact]
    [Trait("Rule", "AUTH-007")]
    public async Task An_unknown_email_fails_like_a_wrong_password_after_the_same_hashing_work()
    {
        _db.SeedUser("owner@example.com", "correct horse");

        var unknownEmail = await SignIn("nobody@example.com", "correct horse");
        var wrongPassword = await SignIn("owner@example.com", "wrong horse");

        unknownEmail.Error.ShouldBe(AuthErrors.InvalidCredentials);
        wrongPassword.Error.ShouldBe(AuthErrors.InvalidCredentials);
        _hasher.VerifiedHashes.ShouldBe([null, FakePasswordHasher.HashOf("correct horse")]);
    }

    [Fact]
    [Trait("Rule", "AUTH-006")]
    public async Task The_email_is_matched_after_trimming_and_lowercasing()
    {
        var user = _db.SeedUser("owner@example.com", "correct horse");

        var session = await SignIn("  Owner@EXAMPLE.com ", "correct horse");

        session.Value.User.Id.ShouldBe(user.Id);
    }

    [Fact]
    [Trait("Rule", "AUTH-002")]
    public async Task Without_a_tenant_the_token_names_the_oldest_membership_and_its_role()
    {
        var user = _db.SeedUser("owner@example.com", "correct horse");
        var newer = _db.SeedTenant("newer-clinic");
        var older = _db.SeedTenant("older-clinic");
        _db.SeedMembership(newer, user, TenantRole.Owner, Later);
        _db.SeedMembership(older, user, TenantRole.Staff, Earlier);

        var session = (await SignIn("owner@example.com", "correct horse")).Value;

        session.Tenant.ShouldBe(new MembershipResponse(older.Id, "older-clinic", older.Name, TenantRole.Staff));
        session.Memberships.Select(membership => membership.Slug).ShouldBe(["older-clinic", "newer-clinic"]);
        _tokens.LastSubject.ShouldNotBeNull();
        _tokens.LastSubject.TenantId.ShouldBe(older.Id);
        _tokens.LastSubject.Role.ShouldBe(TenantRole.Staff);
        session.AccessToken.ShouldBe($"token-for-{user.Id}-in-{older.Id}");
        session.TokenType.ShouldBe("Bearer");
        session.ExpiresAtUtc.ShouldBe(FakeAccessTokenIssuer.ExpiresAtUtc);
    }

    [Fact]
    [Trait("Rule", "AUTH-002")]
    public async Task A_user_with_no_memberships_gets_a_token_that_names_no_tenant()
    {
        _db.SeedUser("operator@example.com", "correct horse");

        var session = (await SignIn("operator@example.com", "correct horse")).Value;

        session.Tenant.ShouldBeNull();
        session.Memberships.ShouldBeEmpty();
        _tokens.LastSubject!.TenantId.ShouldBeNull();
        _tokens.LastSubject.Role.ShouldBeNull();
    }

    [Fact]
    [Trait("Rule", "AUTH-003")]
    public async Task Signing_in_to_a_chosen_tenant_needs_a_membership_there()
    {
        var user = _db.SeedUser("owner@example.com", "correct horse");
        var mine = _db.SeedTenant("my-clinic");
        _db.SeedTenant("their-clinic");
        _db.SeedMembership(mine, user, TenantRole.Owner, Earlier);

        var chosen = await SignIn("owner@example.com", "correct horse", "My-Clinic");
        var notMine = await SignIn("owner@example.com", "correct horse", "their-clinic");
        var unknown = await SignIn("owner@example.com", "correct horse", "no-such-clinic");
        var malformed = await SignIn("owner@example.com", "correct horse", "not a slug!");

        chosen.Value.Tenant!.TenantId.ShouldBe(mine.Id);
        notMine.Error.ShouldBe(AuthErrors.NotAMember);
        unknown.Error.ShouldBe(TenantErrors.NotFound);
        malformed.Error.ShouldBe(TenantErrors.NotFound);
    }

    [Fact]
    public async Task An_outdated_password_hash_is_replaced_on_sign_in()
    {
        var user = _db.SeedUser("owner@example.com", "correct horse");
        _hasher.ReportRehashNeeded = true;

        (await SignIn("owner@example.com", "correct horse")).IsSuccess.ShouldBeTrue();

        user.PasswordHash.ShouldBe(FakePasswordHasher.HashOf("correct horse"));
        _db.SaveCount.ShouldBe(1);
    }

    private Task<Domain.Common.Result<SessionResponse>> SignIn(string email, string password, string? tenantSlug = null)
    {
        var handler = new SignInCommandHandler(_db, _hasher, _db, new SessionIssuer(_db, _db, _tokens));
        return handler.Handle(new SignInCommand(email, password, tenantSlug), TestContext.Current.CancellationToken);
    }
}
