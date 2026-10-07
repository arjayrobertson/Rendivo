using Rendivo.Domain.Tenants;

namespace Rendivo.Domain.UnitTests.Tenants;

public class TenantTests
{
    private static readonly DateTime Now = new(2026, 10, 7, 1, 0, 0, DateTimeKind.Utc);

    [Fact]
    [Trait("Rule", "TEN-001")]
    public void A_new_tenant_is_active_with_the_default_settings()
    {
        var tenant = Tenant.Register("  Smile Dental ", Slug.Create("smile-dental"), "Asia/Manila", Now);

        tenant.Name.ShouldBe("Smile Dental");
        tenant.Slug.Value.ShouldBe("smile-dental");
        tenant.TimeZoneId.ShouldBe("Asia/Manila");
        tenant.BookingPolicy.ShouldBe(BookingPolicy.Default);
        tenant.Status.ShouldBe(TenantStatus.Active);
        tenant.SuspendedAtUtc.ShouldBeNull();
        tenant.CreatedAtUtc.ShouldBe(Now);
        tenant.Id.ShouldNotBe(Guid.Empty);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_tenant_needs_a_name(string name)
    {
        Should.Throw<ArgumentException>(() => Tenant.Register(name, Slug.Create("smile-dental"), "Asia/Manila", Now));
    }

    [Fact]
    public void A_name_is_at_most_100_characters()
    {
        Should.NotThrow(() => Tenant.Register(new string('a', 100), Slug.Create("smile-dental"), "Asia/Manila", Now));
        Should.Throw<ArgumentException>(() => Tenant.Register(new string('a', 101), Slug.Create("smile-dental"), "Asia/Manila", Now));
    }

    [Fact]
    public void A_tenant_time_zone_must_be_an_IANA_id()
    {
        Should.Throw<ArgumentException>(
            () => Tenant.Register("Smile Dental", Slug.Create("smile-dental"), "Singapore Standard Time", Now));
    }

    [Fact]
    [Trait("Feature", "F-020")]
    public void Settings_replace_the_name_time_zone_and_booking_policy()
    {
        var tenant = Tenant.Register("Smile Dental", Slug.Create("smile-dental"), "Asia/Manila", Now);
        var policy = new BookingPolicy(TimeSpan.FromMinutes(30), TimeSpan.FromDays(90), TimeSpan.FromHours(12), 2, TimeSpan.FromMinutes(20));

        tenant.UpdateSettings("Smile Dental Makati", "America/New_York", policy);

        tenant.Name.ShouldBe("Smile Dental Makati");
        tenant.TimeZoneId.ShouldBe("America/New_York");
        tenant.BookingPolicy.ShouldBe(policy);
        tenant.Slug.Value.ShouldBe("smile-dental");
    }

    [Fact]
    [Trait("Rule", "TEN-004")]
    public void Suspending_records_when_and_reactivating_clears_it()
    {
        var tenant = Tenant.Register("Smile Dental", Slug.Create("smile-dental"), "Asia/Manila", Now);

        tenant.Suspend(Now.AddDays(1));

        tenant.IsSuspended.ShouldBeTrue();
        tenant.SuspendedAtUtc.ShouldBe(Now.AddDays(1));

        tenant.Reactivate();

        tenant.Status.ShouldBe(TenantStatus.Active);
        tenant.SuspendedAtUtc.ShouldBeNull();
    }

    [Fact]
    [Trait("Rule", "TEN-004")]
    public void Suspending_a_suspended_tenant_keeps_the_original_time()
    {
        var tenant = Tenant.Register("Smile Dental", Slug.Create("smile-dental"), "Asia/Manila", Now);
        tenant.Suspend(Now.AddDays(1));

        tenant.Suspend(Now.AddDays(2));

        tenant.SuspendedAtUtc.ShouldBe(Now.AddDays(1));
    }
}
