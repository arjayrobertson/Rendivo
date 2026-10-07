using FluentValidation.TestHelper;
using Rendivo.Application.Tenants;

namespace Rendivo.Application.UnitTests.Tenants;

public class RegisterTenantValidatorTests
{
    private static readonly RegisterTenantCommand Valid =
        new("Smile Dental", null, null, "owner@example.com", "correct horse");

    private readonly RegisterTenantCommandValidator _validator = new();

    [Fact]
    public void A_complete_registration_is_valid()
    {
        _validator.TestValidate(Valid).ShouldNotHaveAnyValidationErrors();
        _validator.TestValidate(Valid with { Slug = "smile-dental", TimeZoneId = "Asia/Manila" }).ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void The_business_name_is_required_and_at_most_100_characters()
    {
        _validator.TestValidate(Valid with { BusinessName = " " }).ShouldHaveValidationErrorFor(command => command.BusinessName);
        _validator.TestValidate(Valid with { BusinessName = new string('a', 101) }).ShouldHaveValidationErrorFor(command => command.BusinessName);
        _validator.TestValidate(Valid with { BusinessName = new string('a', 100) }).ShouldNotHaveValidationErrorFor(command => command.BusinessName);
    }

    [Fact]
    [Trait("Rule", "TEN-002")]
    public void A_given_slug_must_be_valid()
    {
        _validator.TestValidate(Valid with { Slug = "Smile--Dental" }).ShouldHaveValidationErrorFor(command => command.Slug);
    }

    [Fact]
    [Trait("Rule", "TEN-002")]
    public void Without_a_slug_the_name_must_have_enough_letters_or_digits_to_make_one()
    {
        _validator.TestValidate(Valid with { BusinessName = "!!" })
            .ShouldHaveValidationErrorFor(command => command.Slug)
            .WithErrorMessage("Choose a web address for the business. One can't be made from its name.");
    }

    [Fact]
    public void A_given_time_zone_must_be_an_IANA_id()
    {
        _validator.TestValidate(Valid with { TimeZoneId = "Singapore Standard Time" }).ShouldHaveValidationErrorFor(command => command.TimeZoneId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("owner")]
    [InlineData("owner@localhost")]
    public void The_email_must_be_valid(string email)
    {
        _validator.TestValidate(Valid with { Email = email }).ShouldHaveValidationErrorFor(command => command.Email);
    }

    [Theory]
    [Trait("Rule", "AUTH-009")]
    [InlineData(7, false)]
    [InlineData(8, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void Passwords_are_8_to_128_characters(int length, bool valid)
    {
        var result = _validator.TestValidate(Valid with { Password = new string('p', length) });

        if (valid)
        {
            result.ShouldNotHaveValidationErrorFor(command => command.Password);
        }
        else
        {
            result.ShouldHaveValidationErrorFor(command => command.Password);
        }
    }
}

[Trait("Feature", "F-020")]
public class UpdateTenantSettingsValidatorTests
{
    private static readonly UpdateTenantSettingsCommand Valid = new("Smile Dental", "Asia/Manila", 120, 60, 1440, 1, 15);

    private readonly UpdateTenantSettingsCommandValidator _validator = new();

    [Fact]
    public void The_default_settings_are_valid()
    {
        _validator.TestValidate(Valid).ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Every_value_is_required()
    {
        var result = _validator.TestValidate(new UpdateTenantSettingsCommand("", "", null, null, null, null, null));

        result.ShouldHaveValidationErrorFor(command => command.Name);
        result.ShouldHaveValidationErrorFor(command => command.TimeZoneId);
        result.ShouldHaveValidationErrorFor(command => command.LeadTimeMinutes);
        result.ShouldHaveValidationErrorFor(command => command.BookingWindowDays);
        result.ShouldHaveValidationErrorFor(command => command.CancellationDeadlineMinutes);
        result.ShouldHaveValidationErrorFor(command => command.MaxGuestBookingsPerDay);
        result.ShouldHaveValidationErrorFor(command => command.SlotIntervalMinutes);
    }

    [Fact]
    public void Values_must_be_within_the_allowed_ranges()
    {
        var tooLow = _validator.TestValidate(Valid with
        {
            LeadTimeMinutes = -1,
            BookingWindowDays = 0,
            CancellationDeadlineMinutes = -1,
            MaxGuestBookingsPerDay = -1,
            SlotIntervalMinutes = 4,
        });
        var tooHigh = _validator.TestValidate(Valid with
        {
            LeadTimeMinutes = 43_201,
            BookingWindowDays = 366,
            CancellationDeadlineMinutes = 43_201,
            MaxGuestBookingsPerDay = 11,
            SlotIntervalMinutes = 121,
        });

        foreach (var result in new[] { tooLow, tooHigh })
        {
            result.ShouldHaveValidationErrorFor(command => command.LeadTimeMinutes);
            result.ShouldHaveValidationErrorFor(command => command.BookingWindowDays);
            result.ShouldHaveValidationErrorFor(command => command.CancellationDeadlineMinutes);
            result.ShouldHaveValidationErrorFor(command => command.MaxGuestBookingsPerDay);
            result.ShouldHaveValidationErrorFor(command => command.SlotIntervalMinutes);
        }
    }

    [Fact]
    public void The_limits_themselves_are_allowed()
    {
        _validator.TestValidate(Valid with { LeadTimeMinutes = 0, BookingWindowDays = 1, CancellationDeadlineMinutes = 0, MaxGuestBookingsPerDay = 0, SlotIntervalMinutes = 5 })
            .ShouldNotHaveAnyValidationErrors();
        _validator.TestValidate(Valid with { LeadTimeMinutes = 43_200, BookingWindowDays = 365, CancellationDeadlineMinutes = 43_200, MaxGuestBookingsPerDay = 10, SlotIntervalMinutes = 120 })
            .ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void The_booking_window_must_be_longer_than_the_lead_time()
    {
        _validator.TestValidate(Valid with { LeadTimeMinutes = 2 * 24 * 60, BookingWindowDays = 2 })
            .ShouldHaveValidationErrorFor(command => command.BookingWindowDays)
            .WithErrorMessage("Make the booking window longer than the lead time.");
    }
}
