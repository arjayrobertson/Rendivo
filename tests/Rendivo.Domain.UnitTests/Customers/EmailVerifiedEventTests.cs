using Rendivo.Domain.Customers;
using Rendivo.Domain.Users;

namespace Rendivo.Domain.UnitTests.Customers;

/// <summary>Verifying an email raises an event the first time, which links customers to accounts (GST-011).</summary>
[Trait("Rule", "GST-011")]
public class EmailVerifiedEventTests
{
    private static readonly DateTime Now = new(2026, 10, 8, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void An_account_raises_email_verified_the_first_time_only()
    {
        var account = User.Create(EmailAddress.Create("maria@example.com"), "hash", Now);

        account.MarkEmailVerified(Now);
        account.MarkEmailVerified(Now.AddDays(1));

        account.EmailVerifiedAtUtc.ShouldBe(Now);
        account.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<AccountEmailVerified>().UserId.ShouldBe(account.Id);
    }

    [Fact]
    public void A_customer_raises_email_verified_the_first_time_only()
    {
        var customer = Customer.Create(Guid.NewGuid(), "Maria Santos", EmailAddress.Create("maria@example.com"), null, Now);

        customer.MarkEmailVerified(Now);
        customer.MarkEmailVerified(Now.AddDays(1));

        customer.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<CustomerEmailVerified>().ShouldSatisfyAllConditions(
            e => e.CustomerId.ShouldBe(customer.Id),
            e => e.TenantId.ShouldBe(customer.TenantId));
    }
}
