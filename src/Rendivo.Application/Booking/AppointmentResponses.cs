using Rendivo.Domain.Booking;
using Rendivo.Domain.Customers;

namespace Rendivo.Application.Booking;

/// <param name="BlockedUntilUtc">When the staff member is free again, after the buffer.</param>
/// <param name="PriceAtBooking">In PHP, as it was when booked.</param>
/// <param name="PendingExpiresAtUtc">For a <c>Pending</c> booking, when it stops holding its time unless its email is verified.</param>
/// <param name="Version">Send it back with a change, so the change fails if someone else changed the appointment first.</param>
/// <param name="DepositAmount">The deposit it was booked with, in PHP; 0 for none (DEP-001).</param>
/// <param name="IsAwaitingCode">A <c>Pending</c> booking waiting for the code emailed to its customer.</param>
/// <param name="IsAwaitingDeposit">A <c>Pending</c> booking waiting for its deposit to be paid (DEP-002).</param>
public sealed record AppointmentResponse(
    Guid Id,
    Guid ServiceId,
    Guid StaffMemberId,
    CustomerResponse Customer,
    DateTime StartUtc,
    DateTime EndUtc,
    DateTime BlockedUntilUtc,
    decimal PriceAtBooking,
    AppointmentStatus Status,
    DateTime? PendingExpiresAtUtc,
    DateTime? CancelledAtUtc,
    bool IsLateCancellation,
    bool IsLateReschedule,
    string Version,
    decimal DepositAmount,
    bool IsAwaitingCode,
    bool IsAwaitingDeposit)
{
    internal static AppointmentResponse From(Appointment appointment, Customer customer) => new(
        appointment.Id,
        appointment.ServiceId,
        appointment.StaffMemberId,
        CustomerResponse.From(customer),
        appointment.StartUtc,
        appointment.EndUtc,
        appointment.BlockedUntilUtc,
        appointment.PriceAtBooking,
        appointment.Status,
        appointment.Status == AppointmentStatus.Pending ? appointment.PendingExpiresAtUtc : null,
        appointment.CancelledAtUtc,
        appointment.IsLateCancellation,
        appointment.IsLateReschedule,
        Convert.ToBase64String(appointment.RowVersion),
        appointment.DepositAmount,
        appointment.Status == AppointmentStatus.Pending && appointment.IsAwaitingCode,
        appointment.Status == AppointmentStatus.Pending && appointment.IsAwaitingDeposit);
}

public sealed record CustomerResponse(Guid Id, string Name, string Email, string? Phone)
{
    internal static CustomerResponse From(Customer customer) => new(customer.Id, customer.Name, customer.Email.Value, customer.Phone);
}

/// <summary>An appointment in a list where its customer isn't needed.</summary>
public sealed record AppointmentSummaryResponse(Guid Id, DateTime StartUtc, DateTime EndUtc, AppointmentStatus Status)
{
    internal static AppointmentSummaryResponse From(Appointment appointment) =>
        new(appointment.Id, appointment.StartUtc, appointment.EndUtc, appointment.Status);
}
