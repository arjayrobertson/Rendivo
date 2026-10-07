using Rendivo.Domain.Tenants;

namespace Rendivo.Domain.UnitTests.Tenants;

public class TimeZonesTests
{
    [Theory]
    [InlineData("Asia/Manila")]
    [InlineData("America/New_York")]
    [InlineData("Europe/London")]
    [InlineData("Australia/Sydney")]
    public void IANA_time_zone_ids_are_valid(string id)
    {
        TimeZones.IsValidId(id).ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Singapore Standard Time")]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("+08:00")]
    public void Other_ids_are_invalid(string? id)
    {
        TimeZones.IsValidId(id).ShouldBeFalse();
    }

    [Fact]
    public void The_default_time_zone_is_valid()
    {
        TimeZones.IsValidId(TimeZones.Default).ShouldBeTrue();
    }
}
