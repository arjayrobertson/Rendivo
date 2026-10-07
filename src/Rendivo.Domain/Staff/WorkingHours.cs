using Rendivo.Domain.Common;

namespace Rendivo.Domain.Staff;

/// <summary>A stored range of a staff member's weekly hours. Changed only through <see cref="StaffMember"/>.</summary>
public sealed class WorkingHours : Entity, ITenantOwned
{
    internal WorkingHours(Guid tenantId, Guid staffMemberId, WorkingHoursRange range)
        : base(NewId())
    {
        TenantId = tenantId;
        StaffMemberId = staffMemberId;
        DayOfWeek = range.Day;
        StartLocal = range.Start;
        EndLocal = range.End;
    }

    // For EF Core.
    private WorkingHours()
    {
    }

    public Guid TenantId { get; private set; }

    public Guid StaffMemberId { get; private set; }

    public DayOfWeek DayOfWeek { get; private set; }

    /// <summary>The start, in the tenant's local time.</summary>
    public TimeOnly StartLocal { get; private set; }

    /// <summary>The end, in the tenant's local time; later than <see cref="StartLocal"/> on the same day.</summary>
    public TimeOnly EndLocal { get; private set; }

    public WorkingHoursRange ToRange() => new(DayOfWeek, StartLocal, EndLocal);
}
