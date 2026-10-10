using Rendivo.Domain.Users;

namespace Rendivo.Application.Abstractions.Data;

/// <summary>One staff member's local date at one tenant: the unit that bookings lock (CON-001).</summary>
public sealed record StaffDay(Guid TenantId, Guid StaffMemberId, DateOnly Date) : IComparable<StaffDay>
{
    public int CompareTo(StaffDay? other) =>
        other is null ? 1 : (TenantId, StaffMemberId, Date).CompareTo((other.TenantId, other.StaffMemberId, other.Date));
}

/// <summary>One guest's local date at one tenant: the unit the guest limit locks (CON-002).</summary>
public sealed record GuestDay(Guid TenantId, EmailAddress Email, DateOnly Date);

/// <summary>
/// Exclusive locks held until the current transaction ends, so the checks made under them still hold when it commits.
/// A transaction takes them in this order, and each kind in ascending order, so requests can't deadlock each other
/// (CON-003): guest day, staff days, code sends.
/// </summary>
public interface IBookingLocks
{
    /// <summary>Guest bookings for one guest on one day happen one at a time (CON-002).</summary>
    /// <exception cref="InvalidOperationException">There is no current transaction.</exception>
    Task LockGuestDayAsync(GuestDay day, CancellationToken cancellationToken);

    /// <summary>Changes to a staff member's appointments on a day happen one at a time (CON-001).</summary>
    /// <exception cref="InvalidOperationException">There is no current transaction.</exception>
    Task LockStaffDaysAsync(IEnumerable<StaffDay> days, CancellationToken cancellationToken);

    /// <summary>
    /// Codes for one email address, and codes requested from one IP address, are sent one at a time, so the send
    /// limits hold (CON-007). Without an IP address, only the email is locked.
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no current transaction.</exception>
    Task LockCodeSendsAsync(EmailAddress email, string? ipAddress, CancellationToken cancellationToken);

    /// <summary>
    /// Attempts to confirm one booking or account happen one at a time: codes entered, so every wrong attempt counts
    /// (GST-008), and deposits paid, so a payment reported twice is recorded once (CON-009).
    /// </summary>
    /// <param name="subjectId">The appointment or user being confirmed.</param>
    /// <exception cref="InvalidOperationException">There is no current transaction.</exception>
    Task LockConfirmationAsync(Guid subjectId, CancellationToken cancellationToken);
}
