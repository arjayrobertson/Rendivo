using Rendivo.Domain.Staff;

namespace Rendivo.Application.Staff;

/// <summary>The current tenant's staff members.</summary>
public interface IStaffMemberRepository
{
    /// <summary>The staff member with their service assignments and working hours.</summary>
    Task<StaffMember?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The staff member linked to an account, with their service assignments and working hours.</summary>
    Task<StaffMember?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>All staff members by name, with their service assignments.</summary>
    Task<IReadOnlyList<StaffMember>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Active staff members by name, only those offering <paramref name="serviceId"/> when it's given.</summary>
    Task<IReadOnlyList<StaffMember>> ListActiveAsync(Guid? serviceId, CancellationToken cancellationToken);

    void Add(StaffMember staffMember);
}

/// <summary>The current tenant's schedule exceptions (time off).</summary>
public interface IScheduleExceptionRepository
{
    Task<ScheduleException?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>A staff member's time off that ends after <paramref name="fromUtc"/>, earliest first.</summary>
    Task<IReadOnlyList<ScheduleException>> ListForStaffMemberAsync(Guid staffMemberId, DateTime fromUtc, CancellationToken cancellationToken);

    /// <summary>A staff member's time off that overlaps <c>[fromUtc, toUtc)</c>.</summary>
    Task<IReadOnlyList<ScheduleException>> ListOverlappingAsync(
        Guid staffMemberId,
        DateTime fromUtc,
        DateTime toUtc,
        CancellationToken cancellationToken);

    void Add(ScheduleException scheduleException);

    void Remove(ScheduleException scheduleException);
}

/// <summary>The current tenant's staff invitations.</summary>
public interface IStaffInvitationRepository
{
    Task<StaffInvitation?> GetByCodeHashAsync(string codeHash, CancellationToken cancellationToken);

    /// <summary>Marks the staff member's unused invitations for removal, so only the newest code works.</summary>
    Task RemoveUnusedAsync(Guid staffMemberId, CancellationToken cancellationToken);

    void Add(StaffInvitation invitation);
}
