using Rendivo.Domain.Customers;
using Rendivo.Domain.Users;

namespace Rendivo.Domain.UnitTests.Customers;

public class CustomerTests
{
    private static readonly DateTime Now = new(2026, 10, 7, 1, 0, 0, DateTimeKind.Utc);

    [Fact]
    [Trait("Rule", "AUTH-012")]
    public void A_guest_becomes_a_registered_customer_of_one_account()
    {
        var customer = Customer.Create(Guid.NewGuid(), "Maria Santos", EmailAddress.Create("maria@example.com"), null, Now);
        var userId = Guid.NewGuid();

        customer.IsGuest.ShouldBeTrue();
        customer.LinkAccount(userId);
        customer.LinkAccount(userId);

        customer.IsGuest.ShouldBeFalse();
        Should.Throw<InvalidOperationException>(() => customer.LinkAccount(Guid.NewGuid()));
    }

    [Fact]
    [Trait("Rule", "GST-007")]
    [Trait("Rule", "AUTH-013")]
    public void Verifying_an_email_keeps_the_first_time()
    {
        var customer = Customer.Create(Guid.NewGuid(), "Maria Santos", EmailAddress.Create("maria@example.com"), null, Now);
        var user = User.Create(EmailAddress.Create("maria@example.com"), "hash", Now);

        user.IsEmailVerified.ShouldBeFalse();
        customer.MarkEmailVerified(Now);
        customer.MarkEmailVerified(Now.AddDays(1));
        user.MarkEmailVerified(Now);
        user.MarkEmailVerified(Now.AddDays(1));

        customer.EmailVerifiedAtUtc.ShouldBe(Now);
        user.EmailVerifiedAtUtc.ShouldBe(Now);
        user.IsEmailVerified.ShouldBeTrue();
    }
}
