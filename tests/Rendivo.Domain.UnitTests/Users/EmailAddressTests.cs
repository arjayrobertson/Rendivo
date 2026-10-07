using Rendivo.Domain.Users;

namespace Rendivo.Domain.UnitTests.Users;

public class EmailAddressTests
{
    [Fact]
    [Trait("Rule", "AUTH-006")]
    public void Emails_are_trimmed_and_lowercased()
    {
        var address = EmailAddress.Create("  Owner@Example.COM ");

        address.Value.ShouldBe("owner@example.com");
    }

    [Fact]
    [Trait("Rule", "AUTH-006")]
    public void Spellings_that_differ_only_in_case_and_spaces_are_the_same_address()
    {
        EmailAddress.Create("Owner@Example.com").ShouldBe(EmailAddress.Create(" owner@example.COM"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no-at-sign")]
    [InlineData("@example.com")]
    [InlineData("owner@")]
    [InlineData("owner@localhost")]
    [InlineData("owner@example.")]
    [InlineData("two@@example.com")]
    [InlineData("first last@example.com")]
    [InlineData("Owner <owner@example.com>")]
    public void Malformed_addresses_are_rejected(string email)
    {
        EmailAddress.TryCreate(email, out var address).ShouldBeFalse();
        address.ShouldBeNull();
    }

    [Fact]
    public void Addresses_longer_than_254_characters_are_rejected()
    {
        var local = new string('a', 64);
        var domain = string.Join('.', Enumerable.Repeat(new string('b', 60), 4)) + ".com"; // 247 characters

        EmailAddress.TryCreate($"{local}@{domain}", out _).ShouldBeFalse();
    }

    [Fact]
    public void Null_is_rejected()
    {
        EmailAddress.TryCreate(null, out _).ShouldBeFalse();
    }
}
