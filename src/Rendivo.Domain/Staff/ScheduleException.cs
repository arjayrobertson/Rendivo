using Rendivo.Domain.Common;

namespace Rendivo.Domain.Staff;

/// <summary>
/// A period when a staff member is unavailable, such as time off or a holiday. It may span several days (SCH-004).
/// </summary>
public sealed class ScheduleException : Entity, ITenantOwned
{
    public const int ReasonMaxLength = 200;

    private ScheduleException(Guid id, Guid tenantId, Guid staffMemberId, DateTime startUtc, DateTime endUtc, string? reason, DateTime createdAtUtc)
        : base(id)
    {
        TenantId = tenantId;
        StaffMemberId = staffMemberId;
        StartUtc = startUtc;
        EndUtc = endUtc;
        Reason = reason;
        CreatedAtUtc = createdAtUtc;
    }

    // For EF Core.
    private ScheduleException()
    {
    }

    public Guid TenantId { get; private set; }

    public Guid StaffMemberId { get; private set; }

    /// <summary>The first instant the staff member is unavailable.</summary>
    public DateTime StartUtc { get; private set; }

    /// <summary>The instant the staff member is available again; the period is <c>[StartUtc, EndUtc)</c>.</summary>
    public DateTime EndUtc { get; private set; }

    public string? Reason { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    /// <exception cref="ArgumentException">The instants aren't UTC, the period doesn't end after it starts, or the reason is too long.</exception>
    public static ScheduleException Create(
        Guid tenantId,
        Guid staffMemberId,
        DateTime startUtc,
        DateTime endUtc,
        string? reason,
        DateTime nowUtc)
    {
        if (startUtc.Kind != DateTimeKind.Utc || endUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Schedule exceptions are given in UTC (TIME-001).");
        }

        if (endUtc <= startUtc)
        {
            throw new ArgumentException("A schedule exception must end after it starts.", nameof(endUtc));
        }

        var trimmedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (trimmedReason?.Length > ReasonMaxLength)
        {
            throw new ArgumentOutOfRangeException(nameof(reason), $"Use at most {ReasonMaxLength} characters.");
        }

        return new ScheduleException(NewId(), tenantId, staffMemberId, startUtc, endUtc, trimmedReason, nowUtc);
    }
}
