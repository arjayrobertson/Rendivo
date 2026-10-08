using Rendivo.Domain.Common;

namespace Rendivo.Domain.Booking;

/// <summary>A change to an appointment, with its status, staff member, and start afterwards (HIS-001).</summary>
public abstract record AppointmentEvent(
    Guid AppointmentId,
    Guid TenantId,
    AppointmentStatus Status,
    Guid StaffMemberId,
    DateTime StartUtc,
    DateTime OccurredAtUtc) : IDomainEvent, ITenantOwned
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
}

/// <summary>Booked, as <c>Confirmed</c> or as <c>Pending</c> until the customer's email is verified.</summary>
public sealed record AppointmentBooked(
    Guid AppointmentId, Guid TenantId, AppointmentStatus Status, Guid StaffMemberId, DateTime StartUtc, DateTime OccurredAtUtc)
    : AppointmentEvent(AppointmentId, TenantId, Status, StaffMemberId, StartUtc, OccurredAtUtc);

/// <summary>A pending booking confirmed with its code (GST-007).</summary>
public sealed record AppointmentConfirmed(
    Guid AppointmentId, Guid TenantId, AppointmentStatus Status, Guid StaffMemberId, DateTime StartUtc, DateTime OccurredAtUtc)
    : AppointmentEvent(AppointmentId, TenantId, Status, StaffMemberId, StartUtc, OccurredAtUtc);

/// <summary>Moved from <paramref name="PreviousStartUtc"/> with <paramref name="PreviousStaffMemberId"/> (BKG-011).</summary>
/// <param name="IsLate">This move was inside the cancellation deadline (BKG-013).</param>
public sealed record AppointmentRescheduled(
    Guid AppointmentId,
    Guid TenantId,
    AppointmentStatus Status,
    Guid StaffMemberId,
    DateTime StartUtc,
    DateTime OccurredAtUtc,
    Guid PreviousStaffMemberId,
    DateTime PreviousStartUtc,
    bool IsLate)
    : AppointmentEvent(AppointmentId, TenantId, Status, StaffMemberId, StartUtc, OccurredAtUtc);

/// <param name="IsLate">Inside the cancellation deadline (BKG-010).</param>
public sealed record AppointmentCancelled(
    Guid AppointmentId, Guid TenantId, AppointmentStatus Status, Guid StaffMemberId, DateTime StartUtc, DateTime OccurredAtUtc, bool IsLate)
    : AppointmentEvent(AppointmentId, TenantId, Status, StaffMemberId, StartUtc, OccurredAtUtc);

public sealed record AppointmentCompleted(
    Guid AppointmentId, Guid TenantId, AppointmentStatus Status, Guid StaffMemberId, DateTime StartUtc, DateTime OccurredAtUtc)
    : AppointmentEvent(AppointmentId, TenantId, Status, StaffMemberId, StartUtc, OccurredAtUtc);

public sealed record AppointmentMarkedNoShow(
    Guid AppointmentId, Guid TenantId, AppointmentStatus Status, Guid StaffMemberId, DateTime StartUtc, DateTime OccurredAtUtc)
    : AppointmentEvent(AppointmentId, TenantId, Status, StaffMemberId, StartUtc, OccurredAtUtc);

/// <summary>A pending booking that wasn't confirmed in time (STS-006).</summary>
public sealed record AppointmentExpired(
    Guid AppointmentId, Guid TenantId, AppointmentStatus Status, Guid StaffMemberId, DateTime StartUtc, DateTime OccurredAtUtc)
    : AppointmentEvent(AppointmentId, TenantId, Status, StaffMemberId, StartUtc, OccurredAtUtc);

/// <summary>
/// The time to remind the customer of an appointment starting at <paramref name="StartUtc"/> has come (NTF-002).
/// Scheduled, not raised by a change: the appointment may have moved or been cancelled since.
/// </summary>
public sealed record AppointmentReminderDue(Guid AppointmentId, Guid TenantId, DateTime StartUtc, DateTime OccurredAtUtc)
    : IDomainEvent, ITenantOwned
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
}

/// <summary>A pending booking's expiry has come (STS-006). Scheduled; it may have been confirmed or cancelled since.</summary>
public sealed record PendingAppointmentExpiryDue(Guid AppointmentId, Guid TenantId, DateTime OccurredAtUtc)
    : IDomainEvent, ITenantOwned
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
}
