using Rendivo.Domain.Common;

namespace Rendivo.Domain.Tenants;

/// <summary>Tenant error codes from docs/specification.md § 8.</summary>
public static class TenantErrors
{
    public static readonly Error NotFound = Error.NotFound(
        "Tenant.NotFound", "We couldn't find this business.");

    public static readonly Error Suspended = Error.Forbidden(
        "Tenant.Suspended", "This business isn't taking bookings right now.");

    public static readonly Error SlugTaken = Error.Conflict(
        "Tenant.SlugTaken", "That web address is already taken. Please choose another.");
}
