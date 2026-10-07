using Rendivo.Domain.Common;

namespace Rendivo.Domain.Staff;

/// <summary>A service a staff member offers (SVC-006). Changed only through <see cref="StaffMember"/>.</summary>
public sealed class StaffService : ITenantOwned
{
    internal StaffService(Guid tenantId, Guid staffMemberId, Guid serviceId)
    {
        TenantId = tenantId;
        StaffMemberId = staffMemberId;
        ServiceId = serviceId;
    }

    // For EF Core.
    private StaffService()
    {
    }

    public Guid TenantId { get; private set; }

    public Guid StaffMemberId { get; private set; }

    public Guid ServiceId { get; private set; }
}
