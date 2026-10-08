using Rendivo.Domain.Common;
using Rendivo.Domain.Tenants;

namespace Rendivo.Domain.Booking;

public enum AppointmentHistoryKind
{
    Booked,
    Confirmed,
    Rescheduled,
    Cancelled,
    Completed,
    NoShow,
    Expired,
}

/// <summary>
/// One change in an appointment's history (HIS-001): what happened, when, who did it, and the appointment's status,
/// staff member, and start afterwards. Its ID is the event's, so an event recorded twice is one entry (HIS-002).
/// </summary>
public sealed class AppointmentHistoryEntry : Entity, ITenantOwned
{
    private AppointmentHistoryEntry(AppointmentEvent change, AppointmentHistoryKind kind, Guid? byUserId, TenantRole? byRole)
        : base(change.Id)
    {
        TenantId = change.TenantId;
        AppointmentId = change.AppointmentId;
        Kind = kind;
        Status = change.Status;
        StaffMemberId = change.StaffMemberId;
        StartUtc = change.StartUtc;
        ByUserId = byUserId;
        ByRole = byRole;
        OccurredAtUtc = change.OccurredAtUtc;
    }

    // For EF Core.
    private AppointmentHistoryEntry()
    {
    }

    public Guid TenantId { get; private set; }

    public Guid AppointmentId { get; private set; }

    public AppointmentHistoryKind Kind { get; private set; }

    public AppointmentStatus Status { get; private set; }

    public Guid StaffMemberId { get; private set; }

    public DateTime StartUtc { get; private set; }

    /// <summary>Where a reschedule moved it from.</summary>
    public Guid? PreviousStaffMemberId { get; private set; }

    /// <summary>Where a reschedule moved it from.</summary>
    public DateTime? PreviousStartUtc { get; private set; }

    /// <summary>A cancellation or reschedule inside the cancellation deadline (BKG-010, BKG-013).</summary>
    public bool IsLate { get; private set; }

    /// <summary>The signed-in user who made the change, or null without one, such as a guest with a code or link.</summary>
    public Guid? ByUserId { get; private set; }

    /// <summary>Their role at the business.</summary>
    public TenantRole? ByRole { get; private set; }

    public DateTime OccurredAtUtc { get; private set; }

    public static AppointmentHistoryEntry For(AppointmentEvent change, Guid? byUserId, TenantRole? byRole) => change switch
    {
        AppointmentBooked => new(change, AppointmentHistoryKind.Booked, byUserId, byRole),
        AppointmentConfirmed => new(change, AppointmentHistoryKind.Confirmed, byUserId, byRole),
        AppointmentRescheduled moved => new(change, AppointmentHistoryKind.Rescheduled, byUserId, byRole)
        {
            PreviousStaffMemberId = moved.PreviousStaffMemberId,
            PreviousStartUtc = moved.PreviousStartUtc,
            IsLate = moved.IsLate,
        },
        AppointmentCancelled cancelled => new(change, AppointmentHistoryKind.Cancelled, byUserId, byRole) { IsLate = cancelled.IsLate },
        AppointmentCompleted => new(change, AppointmentHistoryKind.Completed, byUserId, byRole),
        AppointmentMarkedNoShow => new(change, AppointmentHistoryKind.NoShow, byUserId, byRole),
        AppointmentExpired => new(change, AppointmentHistoryKind.Expired, byUserId, byRole),
        _ => throw new ArgumentOutOfRangeException(nameof(change), change.GetType().Name, "Not a change the history records."),
    };
}
