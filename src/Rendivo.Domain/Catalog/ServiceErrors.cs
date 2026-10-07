using Rendivo.Domain.Common;

namespace Rendivo.Domain.Catalog;

/// <summary>Service error codes from docs/specification.md § 8.</summary>
public static class ServiceErrors
{
    public static readonly Error NotFound = Error.NotFound("Service.NotFound", "We couldn't find this service.");

    /// <summary>Deactivating is refused while active appointments are still to come (SVC-008).</summary>
    public static readonly Error HasUpcomingAppointments = Error.Conflict(
        "Service.HasUpcomingAppointments", "This service has upcoming appointments. Reschedule or cancel them first.");
}
