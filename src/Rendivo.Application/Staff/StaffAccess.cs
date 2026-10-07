using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Staff;

internal static class StaffAccess
{
    /// <summary>
    /// Owners manage every staff member's schedule; staff only their own. Checked against the staff record,
    /// not only the role (AUTH-005).
    /// </summary>
    public static bool CanManageScheduleOf(this ICurrentUser user, StaffMember staffMember) =>
        user.Role == TenantRole.Owner
        || (user.Role == TenantRole.Staff && user.UserId is { } userId && staffMember.UserId == userId);
}
