using Rendivo.Domain.Common;

namespace Rendivo.Domain.Booking;

/// <summary>Booking error codes from docs/specification.md § 8, shared by availability and booking.</summary>
public static class BookingErrors
{
    /// <summary>The staff member doesn't offer the service, or either is inactive (SVC-002, SVC-006, SVC-007).</summary>
    public static readonly Error ServiceNotOffered = Error.RuleViolation(
        "Booking.ServiceNotOffered", "This service isn't available with that staff member.");
}
