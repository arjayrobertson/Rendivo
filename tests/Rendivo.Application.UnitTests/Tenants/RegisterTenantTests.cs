using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Auth;
using Rendivo.Application.Tenants;
using Rendivo.Application.UnitTests.Fakes;
using Rendivo.Domain.Common;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.UnitTests.Tenants;

public class RegisterTenantTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 7, 1, 0, 0, TimeSpan.Zero);

    private readonly FakeDatabase _db = new();
    private readonly FakePasswordHasher _hasher = new();
    private readonly FakeAccessTokenIssuer _tokens = new();

    [Fact]
    [Trait("Rule", "TEN-001")]
    public async Task Registering_creates_the_tenant_the_account_and_an_owner_membership()
    {
        var session = (await Register(new RegisterTenantCommand("Smile Dental", null, null, "Owner@Example.com", "correct horse"))).Value;

        var tenant = _db.Tenants.ShouldHaveSingleItem();
        var user = _db.Users.ShouldHaveSingleItem();
        var membership = _db.Memberships.ShouldHaveSingleItem();
        tenant.Name.ShouldBe("Smile Dental");
        tenant.TimeZoneId.ShouldBe(TimeZones.Default);
        tenant.CreatedAtUtc.ShouldBe(Now.UtcDateTime);
        user.Email.Value.ShouldBe("owner@example.com");
        user.PasswordHash.ShouldBe(FakePasswordHasher.HashOf("correct horse"));
        (membership.TenantId, membership.UserId, membership.Role).ShouldBe((tenant.Id, user.Id, TenantRole.Owner));
        session.Tenant.ShouldBe(new MembershipResponse(tenant.Id, "smile-dental", "Smile Dental", TenantRole.Owner));
    }

    [Fact]
    [Trait("Rule", "TEN-002")]
    public async Task The_slug_is_made_from_the_name_unless_one_is_given()
    {
        await Register(new RegisterTenantCommand("Café Niño's Salon", null, null, "a@example.com", "correct horse"));
        await Register(new RegisterTenantCommand("Smile Dental", "smile-makati", "America/New_York", "b@example.com", "correct horse"));

        _db.Tenants.Select(tenant => tenant.Slug.Value).ShouldBe(["cafe-ninos-salon", "smile-makati"]);
        _db.Tenants[1].TimeZoneId.ShouldBe("America/New_York");
    }

    [Fact]
    [Trait("Rule", "TEN-002")]
    public async Task A_slug_that_is_taken_is_refused_and_nothing_is_saved()
    {
        _db.SeedTenant("smile-dental");

        var result = await Register(new RegisterTenantCommand("Smile Dental", null, null, "owner@example.com", "correct horse"));

        result.Error.ShouldBe(TenantErrors.SlugTaken);
        _db.Tenants.Count.ShouldBe(1);
        _db.Users.ShouldBeEmpty();
        _db.SaveCount.ShouldBe(0);
    }

    [Fact]
    [Trait("Rule", "TEN-002")]
    public async Task A_slug_taken_by_a_simultaneous_registration_is_reported_as_taken()
    {
        _db.BeforeNextSave = () =>
        {
            _db.SeedTenant("smile-dental");
            throw new UniqueConstraintException("A unique index rejected the change.", new InvalidOperationException());
        };

        var result = await Register(new RegisterTenantCommand("Smile Dental", null, null, "owner@example.com", "correct horse"));

        result.Error.ShouldBe(TenantErrors.SlugTaken);
    }

    [Fact]
    public async Task Other_clashes_while_saving_are_left_to_the_caller()
    {
        _db.BeforeNextSave = () => throw new UniqueConstraintException("A unique index rejected the change.", new InvalidOperationException());

        var register = () => Register(new RegisterTenantCommand("Smile Dental", null, null, "owner@example.com", "correct horse"));

        await register.ShouldThrowAsync<UniqueConstraintException>();
    }

    [Fact]
    [Trait("Rule", "AUTH-001")]
    public async Task An_existing_account_adds_the_business_with_its_password()
    {
        var user = _db.SeedUser("owner@example.com", "correct horse");
        var first = _db.SeedTenant("first-clinic");
        _db.SeedMembership(first, user, TenantRole.Owner, Now.UtcDateTime.AddDays(-1));

        var session = (await Register(new RegisterTenantCommand("Second Clinic", null, null, "OWNER@example.com", "correct horse"))).Value;

        _db.Users.ShouldHaveSingleItem().ShouldBeSameAs(user);
        _db.Memberships.Count.ShouldBe(2);
        session.Tenant!.Slug.ShouldBe("second-clinic");
        session.Memberships.Select(membership => membership.Slug).ShouldBe(["first-clinic", "second-clinic"]);
    }

    [Fact]
    [Trait("Rule", "TEN-001")]
    public async Task An_existing_account_with_the_wrong_password_gets_no_business()
    {
        _db.SeedUser("owner@example.com", "correct horse");

        var result = await Register(new RegisterTenantCommand("Second Clinic", null, null, "owner@example.com", "wrong horse"));

        result.Error.ShouldBe(AuthErrors.InvalidCredentials);
        _db.Tenants.ShouldBeEmpty();
        _db.Memberships.ShouldBeEmpty();
    }

    private Task<Result<SessionResponse>> Register(RegisterTenantCommand command)
    {
        var handler = new RegisterTenantCommandHandler(
            _db, _db, _db, _hasher, _db, new SessionIssuer(_db, _db, _tokens), new FixedTimeProvider(Now));
        return handler.Handle(command, TestContext.Current.CancellationToken);
    }
}
