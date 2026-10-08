using Rendivo.Domain.Catalog;
using Rendivo.Domain.Common;

namespace Rendivo.Domain.Booking;

public enum AppointmentStatus
{
    /// <summary>Waiting for the customer to verify their email (GST-002); not active once it expires (GST-009).</summary>
    Pending,
    Confirmed,
    Cancelled,
    Completed,
    NoShow,

    /// <summary>Was <c>Pending</c>, and its email wasn't verified in time (STS-006).</summary>
    Expired,
}

/// <summary>A booking of one service with one staff member for one customer.</summary>
public sealed class Appointment : Entity, ITenantOwned
{
    /// <summary>How long a booking waits for its email to be verified (§ 9, GST-002).</summary>
    public static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(15);

    private Appointment(
        Guid id,
        Guid tenantId,
        Guid staffMemberId,
        Guid serviceId,
        Guid customerId,
        DateTime startUtc,
        TimeSpan duration,
        TimeSpan buffer,
        decimal price,
        AppointmentStatus status,
        DateTime createdAtUtc)
        : base(id)
    {
        TenantId = tenantId;
        StaffMemberId = staffMemberId;
        ServiceId = serviceId;
        CustomerId = customerId;
        StartUtc = startUtc;
        EndUtc = startUtc + duration;
        BlockedUntilUtc = EndUtc + buffer;
        PriceAtBooking = price;
        Status = status;
        PendingExpiresAtUtc = status == AppointmentStatus.Pending ? createdAtUtc + PendingLifetime : null;
        CreatedAtUtc = createdAtUtc;
    }

    // For EF Core.
    private Appointment()
    {
    }

    public Guid TenantId { get; private set; }

    public Guid StaffMemberId { get; private set; }

    public Guid ServiceId { get; private set; }

    public Guid CustomerId { get; private set; }

    public DateTime StartUtc { get; private set; }

    /// <summary>When the service ends: the start plus the service's duration when it was booked (BKG-008).</summary>
    public DateTime EndUtc { get; private set; }

    /// <summary>When the staff member is free again: the end plus the buffer when it was booked (BKG-008).</summary>
    public DateTime BlockedUntilUtc { get; private set; }

    /// <summary>The service's price when it was booked, in PHP (BKG-008).</summary>
    public decimal PriceAtBooking { get; private set; }

    public AppointmentStatus Status { get; private set; }

    /// <summary>When a <see cref="AppointmentStatus.Pending"/> booking stops being active (GST-002, GST-009).</summary>
    public DateTime? PendingExpiresAtUtc { get; private set; }

    public DateTime? CancelledAtUtc { get; private set; }

    /// <summary>Cancelled less than the cancellation deadline before the start (BKG-010).</summary>
    public bool IsLateCancellation { get; private set; }

    /// <summary>Rescheduled less than the cancellation deadline before its start (BKG-013).</summary>
    public bool IsLateReschedule { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>
    /// A hash of the secret in the customer's link to view, cancel, or reschedule the booking without signing in
    /// (GST-012), or null if none was issued. The secret itself isn't stored.
    /// </summary>
    public string? ManageTokenHash { get; private set; }

    /// <summary>Changes with every save; a change based on an older copy fails (STS-004).</summary>
    public byte[] RowVersion { get; private set; } = [];

    public TimeSpan Duration => EndUtc - StartUtc;

    public TimeSpan Buffer => BlockedUntilUtc - EndUtc;

    /// <summary>A confirmed booking that keeps the service's duration, buffer, and price as they are now (BKG-008).</summary>
    public static Appointment Book(Guid tenantId, Guid staffMemberId, Service service, Guid customerId, DateTime startUtc, DateTime nowUtc) =>
        Booked(new(NewId(), tenantId, staffMemberId, service.Id, customerId, startUtc, service.Duration, service.Buffer, service.Price, AppointmentStatus.Confirmed, nowUtc), nowUtc);

    /// <summary>
    /// A booking that waits <see cref="PendingLifetime"/> for the customer to verify their email (GST-002). It holds
    /// its time until then (GST-009).
    /// </summary>
    public static Appointment BookPending(Guid tenantId, Guid staffMemberId, Service service, Guid customerId, DateTime startUtc, DateTime nowUtc) =>
        Booked(new(NewId(), tenantId, staffMemberId, service.Id, customerId, startUtc, service.Duration, service.Buffer, service.Price, AppointmentStatus.Pending, nowUtc), nowUtc);

    /// <summary>Not active because its email wasn't verified in time (GST-009): expired, or pending past its expiry.</summary>
    public bool HasExpiredAt(DateTime nowUtc) =>
        Status == AppointmentStatus.Expired || (Status == AppointmentStatus.Pending && PendingExpiresAtUtc <= nowUtc);

    /// <summary>Confirmed, or pending and not expired. Only active appointments block time and count toward limits.</summary>
    public bool IsActiveAt(DateTime nowUtc) =>
        Status == AppointmentStatus.Confirmed
        || (Status == AppointmentStatus.Pending && PendingExpiresAtUtc > nowUtc);

    /// <summary>Pending to Confirmed, once the customer's email is verified in time (GST-007, GST-009).</summary>
    public Result Confirm(DateTime nowUtc)
    {
        if (HasExpiredAt(nowUtc))
        {
            return Result.Failure(BookingErrors.PendingExpired);
        }

        if (Status != AppointmentStatus.Pending)
        {
            return Result.Failure(AppointmentErrors.InvalidStatusTransition);
        }

        Status = AppointmentStatus.Confirmed;
        Raise(new AppointmentConfirmed(Id, TenantId, Status, StaffMemberId, StartUtc, nowUtc));
        return Result.Success();
    }

    /// <summary>Pending to Expired, once it's past its expiry without being confirmed (STS-006).</summary>
    public Result Expire(DateTime nowUtc)
    {
        if (Status != AppointmentStatus.Pending || PendingExpiresAtUtc > nowUtc)
        {
            return Result.Failure(AppointmentErrors.InvalidStatusTransition);
        }

        Status = AppointmentStatus.Expired;
        Raise(new AppointmentExpired(Id, TenantId, Status, StaffMemberId, StartUtc, nowUtc));
        return Result.Success();
    }

    /// <summary>Stores the hash of the secret in the customer's manage link, replacing any earlier one (GST-012).</summary>
    public void SetManageTokenHash(string manageTokenHash)
    {
        ArgumentException.ThrowIfNullOrEmpty(manageTokenHash);

        ManageTokenHash = manageTokenHash;
    }

    /// <summary>Pending or Confirmed to Cancelled; late inside the cancellation deadline (BKG-010, STS-001).</summary>
    public Result Cancel(DateTime nowUtc, TimeSpan cancellationDeadline)
    {
        if (Status is not (AppointmentStatus.Pending or AppointmentStatus.Confirmed))
        {
            return Result.Failure(AppointmentErrors.InvalidStatusTransition);
        }

        Status = AppointmentStatus.Cancelled;
        CancelledAtUtc = nowUtc;
        IsLateCancellation = nowUtc > StartUtc - cancellationDeadline;
        Raise(new AppointmentCancelled(Id, TenantId, Status, StaffMemberId, StartUtc, nowUtc, IsLateCancellation));

        return Result.Success();
    }

    /// <summary>
    /// Moves the appointment, keeping its ID, price, duration, and buffer (BKG-011). Only Pending or Confirmed
    /// appointments move; inside the cancellation deadline it's flagged late (BKG-013). The caller checks the
    /// booking rules for the new time first (BKG-012).
    /// </summary>
    public Result Reschedule(Guid staffMemberId, DateTime startUtc, DateTime nowUtc, TimeSpan cancellationDeadline)
    {
        if (Status is not (AppointmentStatus.Pending or AppointmentStatus.Confirmed))
        {
            return Result.Failure(AppointmentErrors.InvalidStatusTransition);
        }

        var isLate = nowUtc > StartUtc - cancellationDeadline;
        IsLateReschedule |= isLate;
        var (previousStaffMemberId, previousStartUtc) = (StaffMemberId, StartUtc);
        var duration = Duration;
        var buffer = Buffer;
        StaffMemberId = staffMemberId;
        StartUtc = startUtc;
        EndUtc = startUtc + duration;
        BlockedUntilUtc = EndUtc + buffer;
        Raise(new AppointmentRescheduled(Id, TenantId, Status, StaffMemberId, StartUtc, nowUtc, previousStaffMemberId, previousStartUtc, isLate));

        return Result.Success();
    }

    /// <summary>Confirmed to Completed, once the appointment has started (STS-003).</summary>
    public Result Complete(DateTime nowUtc) => Finish(AppointmentStatus.Completed, nowUtc);

    /// <summary>Confirmed to NoShow, once the appointment has started (STS-003).</summary>
    public Result MarkNoShow(DateTime nowUtc) => Finish(AppointmentStatus.NoShow, nowUtc);

    private Result Finish(AppointmentStatus status, DateTime nowUtc)
    {
        if (Status != AppointmentStatus.Confirmed || nowUtc < StartUtc)
        {
            return Result.Failure(AppointmentErrors.InvalidStatusTransition);
        }

        Status = status;
        Raise(status == AppointmentStatus.Completed
            ? new AppointmentCompleted(Id, TenantId, Status, StaffMemberId, StartUtc, nowUtc)
            : new AppointmentMarkedNoShow(Id, TenantId, Status, StaffMemberId, StartUtc, nowUtc));
        return Result.Success();
    }

    private static Appointment Booked(Appointment appointment, DateTime nowUtc)
    {
        appointment.Raise(new AppointmentBooked(
            appointment.Id, appointment.TenantId, appointment.Status, appointment.StaffMemberId, appointment.StartUtc, nowUtc));
        return appointment;
    }
}
