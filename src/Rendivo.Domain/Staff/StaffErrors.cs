using Rendivo.Domain.Common;

namespace Rendivo.Domain.Staff;

/// <summary>Staff error codes from docs/specification.md § 8.</summary>
public static class StaffErrors
{
    public static readonly Error NotFound = Error.NotFound(
        "Staff.NotFound", "We couldn't find this staff member.");

    /// <summary>Deactivating is refused while active appointments are still to come (SVC-008).</summary>
    public static readonly Error HasUpcomingAppointments = Error.Conflict(
        "Staff.HasUpcomingAppointments", "This staff member has upcoming appointments. Reschedule or cancel them first.");

    public static readonly Error TimeOffNotFound = Error.NotFound(
        "TimeOff.NotFound", "We couldn't find this time off.");

    /// <summary>One answer for unknown, used, and expired codes, so a guess reveals nothing.</summary>
    public static readonly Error InvitationInvalid = Error.NotFound(
        "Staff.InvitationInvalid", "This invitation isn't valid anymore. Ask the business for a new one.");

    public static readonly Error AlreadyHasAccount = Error.Conflict(
        "Staff.AlreadyHasAccount", "This staff member already has an account.");

    public static readonly Error AccountInUse = Error.Conflict(
        "Staff.AccountInUse", "This account already belongs to another staff member at this business.");
}
