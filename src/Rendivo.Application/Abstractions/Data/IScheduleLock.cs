namespace Rendivo.Application.Abstractions.Data;

/// <summary>One staff member's local date at one tenant: the unit that bookings lock (CON-001).</summary>
public sealed record StaffDay(Guid TenantId, Guid StaffMemberId, DateOnly Date) : IComparable<StaffDay>
{
    public int CompareTo(StaffDay? other) =>
        other is null ? 1 : (TenantId, StaffMemberId, Date).CompareTo((other.TenantId, other.StaffMemberId, other.Date));
}

public interface IScheduleLock
{
    /// <summary>
    /// Holds an exclusive lock on each staff day until the current transaction ends, so changes to a staff member's
    /// appointments on a day happen one at a time (CON-001). Locks are taken in ascending order, so requests that lock
    /// several days can't deadlock each other (CON-003).
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no current transaction.</exception>
    Task LockStaffDaysAsync(IEnumerable<StaffDay> days, CancellationToken cancellationToken);
}
