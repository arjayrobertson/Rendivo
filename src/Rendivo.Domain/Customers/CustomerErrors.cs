using Rendivo.Domain.Common;

namespace Rendivo.Domain.Customers;

/// <summary>Customer account error codes from docs/specification.md § 8.</summary>
public static class CustomerErrors
{
    /// <summary>The account already has a role at this business (AUTH-012).</summary>
    public static readonly Error AlreadyRegistered = Error.Conflict(
        "Customer.AlreadyRegistered", "This account already belongs to this business. Please sign in instead.");

    /// <summary>The account's email must be verified first (AUTH-013).</summary>
    public static readonly Error EmailNotVerified = Error.Forbidden(
        "Customer.EmailNotVerified", "Please verify your email address to see and change your bookings.");

    public static readonly Error EmailAlreadyVerified = Error.Conflict(
        "Customer.EmailAlreadyVerified", "Your email address is already verified.");

    /// <summary>Unknown, or another business's customer (TEN-005).</summary>
    public static readonly Error NotFound = Error.NotFound("Customer.NotFound", "We couldn't find this customer.");
}
