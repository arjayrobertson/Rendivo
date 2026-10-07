using Rendivo.Domain.Catalog;

namespace Rendivo.Domain.UnitTests.Catalog;

public class ServiceTests
{
    private static readonly DateTime Now = new(2026, 10, 7, 1, 0, 0, DateTimeKind.Utc);
    private static readonly Guid TenantId = Guid.NewGuid();

    [Fact]
    [Trait("Rule", "SVC-001")]
    public void A_service_has_a_name_duration_buffer_and_price()
    {
        var service = Service.Create(TenantId, " Cleaning ", TimeSpan.FromMinutes(45), TimeSpan.FromMinutes(15), 1_250.50m, Now);

        service.ShouldSatisfyAllConditions(
            s => s.Name.ShouldBe("Cleaning"),
            s => s.Duration.ShouldBe(TimeSpan.FromMinutes(45)),
            s => s.Buffer.ShouldBe(TimeSpan.FromMinutes(15)),
            s => s.Price.ShouldBe(1_250.50m),
            s => s.IsActive.ShouldBeTrue(),
            s => s.TenantId.ShouldBe(TenantId));
    }

    [Fact]
    [Trait("Rule", "SVC-001")]
    public void The_limits_themselves_are_allowed()
    {
        Should.NotThrow(() => Service.Create(TenantId, "Quick check", TimeSpan.FromMinutes(1), TimeSpan.Zero, 0m, Now));
        Should.NotThrow(() => Service.Create(TenantId, new string('a', 100), Service.MaxDuration, Service.MaxBuffer, Service.MaxPrice, Now));
    }

    public static TheoryData<TimeSpan, TimeSpan, decimal> InvalidValues => new()
    {
        { TimeSpan.Zero, TimeSpan.Zero, 0m },
        { TimeSpan.FromSeconds(90), TimeSpan.Zero, 0m },
        { Service.MaxDuration + TimeSpan.FromMinutes(1), TimeSpan.Zero, 0m },
        { TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(-1), 0m },
        { TimeSpan.FromMinutes(30), Service.MaxBuffer + TimeSpan.FromMinutes(1), 0m },
        { TimeSpan.FromMinutes(30), TimeSpan.Zero, -0.01m },
        { TimeSpan.FromMinutes(30), TimeSpan.Zero, 10.005m },
        { TimeSpan.FromMinutes(30), TimeSpan.Zero, Service.MaxPrice + 1m },
    };

    [Theory]
    [Trait("Rule", "SVC-001")]
    [MemberData(nameof(InvalidValues))]
    public void Values_outside_the_rules_are_rejected(TimeSpan duration, TimeSpan buffer, decimal price)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => Service.Create(TenantId, "Cleaning", duration, buffer, price, Now));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void A_service_needs_a_name(string name)
    {
        Should.Throw<ArgumentException>(() => Service.Create(TenantId, name, TimeSpan.FromMinutes(30), TimeSpan.Zero, 0m, Now));
    }

    [Fact]
    [Trait("Rule", "SVC-004")]
    public void Deactivating_keeps_the_service_and_reactivating_restores_it()
    {
        var service = Service.Create(TenantId, "Cleaning", TimeSpan.FromMinutes(30), TimeSpan.Zero, 0m, Now);

        service.Deactivate();
        service.IsActive.ShouldBeFalse();

        service.Activate();
        service.IsActive.ShouldBeTrue();
    }
}
