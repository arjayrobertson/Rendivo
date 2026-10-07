using Rendivo.Domain.Common;

namespace Rendivo.Domain.Staff;

/// <summary>
/// A person who performs services and has a schedule. They may have no account (SVC-005); one is linked when they
/// accept an invitation (AUTH-011).
/// </summary>
public sealed class StaffMember : Entity, ITenantOwned
{
    public const int DisplayNameMaxLength = 100;

    private readonly List<StaffService> _services = [];
    private readonly List<WorkingHours> _workingHours = [];

    private StaffMember(Guid id, Guid tenantId, string displayName, DateTime createdAtUtc)
        : base(id)
    {
        TenantId = tenantId;
        DisplayName = displayName;
        IsActive = true;
        CreatedAtUtc = createdAtUtc;
    }

    // For EF Core.
    private StaffMember()
    {
        DisplayName = null!;
    }

    public Guid TenantId { get; private set; }

    /// <summary>The staff member's account, or null if they have none.</summary>
    public Guid? UserId { get; private set; }

    public string DisplayName { get; private set; }

    /// <summary>Inactive staff can't be booked or shown in availability (SVC-007).</summary>
    public bool IsActive { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public IReadOnlyCollection<StaffService> Services => _services.AsReadOnly();

    public IReadOnlyCollection<WorkingHours> WorkingHours => _workingHours.AsReadOnly();

    public static StaffMember Create(Guid tenantId, string displayName, DateTime nowUtc) =>
        new(NewId(), tenantId, ValidDisplayName(displayName), nowUtc);

    public void Rename(string displayName) => DisplayName = ValidDisplayName(displayName);

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;

    /// <summary>Replaces the services this staff member offers (SVC-006). Repeated IDs count once.</summary>
    public void AssignServices(IEnumerable<Guid> serviceIds)
    {
        var wanted = serviceIds.ToHashSet();

        _services.RemoveAll(assignment => !wanted.Contains(assignment.ServiceId));
        foreach (var serviceId in wanted.Where(id => _services.TrueForAll(assignment => assignment.ServiceId != id)))
        {
            _services.Add(new StaffService(TenantId, Id, serviceId));
        }
    }

    /// <summary>Replaces the weekly working hours (SCH-001). Ranges on the same day must not overlap (SCH-002).</summary>
    /// <exception cref="ArgumentException">Two ranges overlap.</exception>
    public void SetWorkingHours(IEnumerable<WorkingHoursRange> ranges)
    {
        var ordered = ranges.OrderBy(range => range.Day).ThenBy(range => range.Start).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].Overlaps(ordered[i - 1]))
            {
                throw new ArgumentException($"Working hours overlap on {ordered[i].Day} (SCH-002).", nameof(ranges));
            }
        }

        _workingHours.Clear();
        _workingHours.AddRange(ordered.Select(range => new WorkingHours(TenantId, Id, range)));
    }

    /// <summary>Links the account that accepted this staff member's invitation (AUTH-011).</summary>
    /// <exception cref="InvalidOperationException">An account is already linked.</exception>
    public void LinkAccount(Guid userId)
    {
        if (UserId is not null)
        {
            throw new InvalidOperationException("This staff member already has an account.");
        }

        UserId = userId;
    }

    private static string ValidDisplayName(string displayName)
    {
        var trimmed = displayName.Trim();
        ArgumentException.ThrowIfNullOrEmpty(trimmed, nameof(displayName));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, DisplayNameMaxLength, nameof(displayName));

        return trimmed;
    }
}
