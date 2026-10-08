namespace Rendivo.Application.Abstractions.Tenancy;

/// <summary>
/// The tenant the current request acts in (decision #15): the tenant named by the signed-in user's token, or on
/// public routes (<c>/t/{slug}/…</c>) the tenant the slug names. Queries on tenant-owned data are limited to it (TEN-003).
/// </summary>
public interface ITenantContext
{
    /// <summary>The current tenant, or null when the request has none.</summary>
    Guid? TenantId { get; }
}

/// <summary>
/// Chooses the tenant for work outside a request's own tenant, such as handling a domain event from the outbox in the
/// event's tenant. Requests get theirs from the token or the slug.
/// </summary>
public interface ITenantSelector
{
    void Use(Guid tenantId);
}

public static class TenantContextExtensions
{
    /// <summary>The current tenant, for code that only runs on routes that require one.</summary>
    /// <exception cref="InvalidOperationException">The request has no tenant.</exception>
    public static Guid RequiredTenantId(this ITenantContext context) =>
        context.TenantId ?? throw new InvalidOperationException("This request has no tenant. Require one on the endpoint.");
}
