using Rendivo.Domain.Tenants;

namespace Rendivo.Domain.UnitTests.Tenants;

[Trait("Rule", "TEN-002")]
public class SlugTests
{
    [Theory]
    [InlineData("abc")]
    [InlineData("smile-dental")]
    [InlineData("clinic-24-7")]
    [InlineData("a1b2c3")]
    public void Lowercase_letters_digits_and_single_hyphens_are_valid(string value)
    {
        Slug.Create(value).Value.ShouldBe(value);
    }

    [Fact]
    public void Case_and_surrounding_spaces_are_normalized()
    {
        Slug.Create("  Smile-Dental ").Value.ShouldBe("smile-dental");
    }

    [Fact]
    public void Fifty_characters_is_the_longest_slug()
    {
        Slug.TryCreate(new string('a', 50), out _).ShouldBeTrue();
        Slug.TryCreate(new string('a', 51), out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("-smile")]
    [InlineData("smile-")]
    [InlineData("smile--dental")]
    [InlineData("smile_dental")]
    [InlineData("smile dental")]
    [InlineData("café")]
    [InlineData("smile.dental")]
    public void Invalid_slugs_are_rejected(string value)
    {
        Slug.TryCreate(value, out var slug).ShouldBeFalse();
        slug.ShouldBeNull();
    }

    [Theory]
    [InlineData("Smile Dental", "smile-dental")]
    [InlineData("Café Niño's Salon", "cafe-ninos-salon")]
    [InlineData("Dr. Cruz & Sons Clinic", "dr-cruz-sons-clinic")]
    [InlineData("  --Bright Smiles!--  ", "bright-smiles")]
    [InlineData("Clinic 24/7", "clinic-24-7")]
    public void A_slug_is_made_from_a_business_name(string name, string expected)
    {
        Slug.FromName(name)?.Value.ShouldBe(expected);
    }

    [Fact]
    public void A_slug_made_from_a_long_name_is_cut_at_a_word_boundary_that_isnt_a_hyphen()
    {
        var name = string.Join(' ', Enumerable.Repeat("dental", 12)); // "dental dental ..." is 83 characters

        var slug = Slug.FromName(name);

        slug.ShouldNotBeNull();
        slug.Value.Length.ShouldBeLessThanOrEqualTo(Slug.MaxLength);
        slug.Value.ShouldNotEndWith("-");
    }

    [Theory]
    [InlineData("!!")]
    [InlineData("AB")]
    [InlineData("歯科医院")]
    public void No_slug_is_made_from_a_name_with_too_few_letters_or_digits(string name)
    {
        Slug.FromName(name).ShouldBeNull();
    }
}
