using Rendivo.Domain.Catalog;
using Rendivo.Domain.Common;

namespace Rendivo.Domain.Booking;

public enum AppointmentStatus
{
    /// <summary>Waiting for the customer to verify their email (1E); not active once it expires (GST-009).</summary>
    Pending,
    Confirmed,
    Cancelled,
    Completed,
    NoShow,
}

/// <summary>A booking of one service with one staff member for one customer.</summary>
public sealed class Appointment : Entity, ITenantOwned
{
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
        Status = AppointmentStatus.Confirmed;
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

    /// <summary>When a <see cref="AppointmentStatus.Pending"/> booking stops being active (GST-002, from 1E).</summary>
    public DateTime? PendingExpiresAtUtc { get; private set; }

    public DateTime? CancelledAtUtc { get; private set; }

    /// <summary>Cancelled less than the cancellation deadline before the start (BKG-010).</summary>
    public bool IsLateCancellation { get; private set; }

    /// <summary>Rescheduled less than the cancellation deadline before its start (BKG-013).</summary>
    public bool IsLateReschedule { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>Changes with every save; a change based on an older copy fails (STS-004).</summary>
    public byte[] RowVersion { get; private set; } = [];

    public TimeSpan Duration => EndUtc - StartUtc;

    public TimeSpan Buffer => BlockedUntilUtc - EndUtc;

    /// <summary>A confirmed booking that keeps the service's duration, buffer, and price as they are now (BKG-008).</summary>
    public static Appointment Book(Guid tenantId, Guid staffMemberId, Service service, Guid customerId, DateTime startUtc, DateTime nowUtc) =>
        new(NewId(), tenantId, staffMemberId, service.Id, customerId, startUtc, service.Duration, service.Buffer, service.Price, nowUtc);

    /// <summary>Confirmed, or pending and not expired. Only active appointments block time and count toward limits.</summary>
    public bool IsActiveAt(DateTime nowUtc) =>
        Status == AppointmentStatus.Confirmed
        || (Status == AppointmentStatus.Pending && PendingExpiresAtUtc > nowUtc);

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

        IsLateReschedule |= nowUtc > StartUtc - cancellationDeadline;
        var duration = Duration;
        var buffer = Buffer;
        StaffMemberId = staffMemberId;
        StartUtc = startUtc;
        EndUtc = startUtc + duration;
        BlockedUntilUtc = EndUtc + buffer;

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
        return Result.Success();
    }
}
