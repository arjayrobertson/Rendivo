using Rendivo.Domain.Common;

namespace Rendivo.Domain.Customers;

/// <summary>A customer's email was verified at their business, for the first time (GST-007, AUTH-013).</summary>
public sealed record CustomerEmailVerified(Guid CustomerId, Guid TenantId, DateTime OccurredAtUtc) : IDomainEvent, ITenantOwned
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
}

/// <summary>
/// The business's customer with the account's email is to be linked to the account (GST-011). Published for each
/// business when linking reaches every business, so each is linked acting in its own tenant.
/// </summary>
public sealed record CustomerAccountLinkDue(Guid TenantId, Guid UserId, DateTime OccurredAtUtc) : IDomainEvent, ITenantOwned
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
}
