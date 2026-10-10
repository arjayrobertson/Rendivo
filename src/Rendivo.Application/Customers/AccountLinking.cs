using Microsoft.Extensions.Options;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Booking;
using Rendivo.Application.Tenants;
using Rendivo.Application.Users;
using Rendivo.Domain.Customers;
using Rendivo.Domain.Tenants;
using Rendivo.Domain.Users;

namespace Rendivo.Application.Customers;

/// <summary>Which businesses' customer records join an account (GST-011).</summary>
public enum AccountLinking
{
    /// <summary>Only the business where the customer registers (AUTH-012).</summary>
    PerBusiness,

    /// <summary>Every business with a customer with the account's email, once that email is verified.</summary>
    AllBusinesses,
}

/// <summary>The <c>Customers</c> configuration section (§ 9.2).</summary>
public sealed class CustomerOptions
{
    public const string SectionName = "Customers";

    public AccountLinking AccountLinking { get; set; } = AccountLinking.PerBusiness;
}

/// <summary>Looks across businesses, for linking customers to accounts (GST-011).</summary>
public interface ICustomerDirectory
{
    /// <summary>The businesses with a customer with this email that has no account. Only their IDs cross tenants.</summary>
    Task<IReadOnlyList<Guid>> ListTenantsWithUnlinkedCustomerAsync(EmailAddress email, CancellationToken cancellationToken);
}

/// <summary>
/// With <see cref="AccountLinking.AllBusinesses"/>, links customers at every business to the account with their email
/// once it's verified (GST-011): when the account's email is verified, each business with such a customer gets a
/// <see cref="CustomerAccountLinkDue"/>, handled in its own tenant; and a customer verified later is linked to a
/// verified account. A customer is linked with a Customer membership, unless the account has another role there.
/// </summary>
internal sealed class AccountLinker(
    IOptions<CustomerOptions> options,
    ICustomerDirectory directory,
    IUserRepository users,
    ITenantMembershipRepository memberships,
    ICustomerRepository customers,
    IEventScheduler events,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : IDomainEventHandler<AccountEmailVerified>,
        IDomainEventHandler<CustomerAccountLinkDue>,
        IDomainEventHandler<CustomerEmailVerified>
{
    private bool LinksEveryBusiness => options.Value.AccountLinking == AccountLinking.AllBusinesses;

    public async Task HandleAsync(AccountEmailVerified domainEvent, EventActor actor, CancellationToken cancellationToken)
    {
        if (!LinksEveryBusiness || await users.GetByIdAsync(domainEvent.UserId, cancellationToken) is not { IsEmailVerified: true } account)
        {
            return;
        }

        var tenantIds = await directory.ListTenantsWithUnlinkedCustomerAsync(account.Email, cancellationToken);
        if (tenantIds.Count == 0)
        {
            return;
        }

        foreach (var tenantId in tenantIds)
        {
            events.Publish(new CustomerAccountLinkDue(tenantId, account.Id, timeProvider.GetUtcNow().UtcDateTime));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task HandleAsync(CustomerAccountLinkDue domainEvent, EventActor actor, CancellationToken cancellationToken)
    {
        if (await users.GetByIdAsync(domainEvent.UserId, cancellationToken) is { IsEmailVerified: true } account)
        {
            await LinkAsync(await customers.GetByEmailAsync(account.Email, cancellationToken), account, cancellationToken);
        }
    }

    public async Task HandleAsync(CustomerEmailVerified domainEvent, EventActor actor, CancellationToken cancellationToken)
    {
        if (LinksEveryBusiness
            && await customers.GetByIdAsync(domainEvent.CustomerId, cancellationToken) is { IsGuest: true } customer
            && await users.GetByEmailAsync(customer.Email, cancellationToken) is { IsEmailVerified: true } account)
        {
            await LinkAsync(customer, account, cancellationToken);
        }
    }

    private async Task LinkAsync(Customer? customer, User account, CancellationToken cancellationToken)
    {
        // Already linked, or the account is the business's owner or staff, who can't also be its customer (AUTH-012).
        if (customer is not { IsGuest: true } || await memberships.GetInCurrentTenantAsync(account.Id, cancellationToken) is not null)
        {
            return;
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        memberships.Add(TenantMembership.Create(customer.TenantId, account.Id, TenantRole.Customer, nowUtc));
        customer.LinkAccount(account.Id);
        customer.MarkEmailVerified(nowUtc);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintException)
        {
            // Linked meanwhile, for example by the customer registering at this business.
        }
    }
}
