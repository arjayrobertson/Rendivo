using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Staff;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Common;
using Rendivo.Domain.Customers;
using Rendivo.Domain.Scheduling;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;
using Rendivo.Domain.Users;

namespace Rendivo.Application.Booking;

/// <summary>Locks and checks a staff member's schedule, and a guest's limit, for a booking or a reschedule.</summary>
internal sealed class BookingSchedule(
    IBookingLocks locks,
    IScheduleExceptionRepository timeOff,
    IAppointmentRepository appointments)
{
    /// <summary>
    /// The staff days an appointment's <c>[startUtc, blockedUntilUtc)</c> touches: its local start date, and the next
    /// one when its buffer runs past midnight. Two overlapping appointments always share one, so they can't both pass
    /// the overlap check (CON-001). An appointment is shorter than a day, so it touches at most two.
    /// </summary>
    public static IEnumerable<StaffDay> DaysOf(Tenant tenant, Guid staffMemberId, DateTime startUtc, DateTime blockedUntilUtc)
    {
        var timeZone = TimeZoneOf(tenant);
        var first = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(startUtc, timeZone));
        var last = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(blockedUntilUtc, timeZone));

        for (var date = first; date <= last; date = date.AddDays(1))
        {
            yield return new StaffDay(tenant.Id, staffMemberId, date);
        }
    }

    public static TimeZoneInfo TimeZoneOf(Tenant tenant) => TimeZoneInfo.FindSystemTimeZoneById(tenant.TimeZoneId);

    /// <summary>The tenant's local date at an instant (TIME-002).</summary>
    public static DateOnly LocalDateOf(Tenant tenant, DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneOf(tenant)));

    public Task LockAsync(IEnumerable<StaffDay> days, CancellationToken cancellationToken) =>
        locks.LockStaffDaysAsync(days, cancellationToken);

    /// <summary>
    /// Locks a guest's local date for the guest limit (CON-002). Take it before the staff days (CON-003).
    /// </summary>
    public Task LockGuestDayAsync(Tenant tenant, Customer customer, DateTime startUtc, CancellationToken cancellationToken) =>
        LockGuestDayAsync(tenant, customer.Email, startUtc, cancellationToken);

    /// <inheritdoc cref="LockGuestDayAsync(Tenant, Customer, DateTime, CancellationToken)"/>
    public Task LockGuestDayAsync(Tenant tenant, EmailAddress email, DateTime startUtc, CancellationToken cancellationToken) =>
        locks.LockGuestDayAsync(new GuestDay(tenant.Id, email, LocalDateOf(tenant, startUtc)), cancellationToken);

    /// <summary>
    /// Whether a guest may hold another active appointment on the local date <paramref name="startUtc"/> falls on, or
    /// the rule it breaks (GST-003–GST-006). Run it under the guest day's lock.
    /// </summary>
    /// <param name="ignoreAppointmentId">An appointment being moved, which doesn't count against its new date (GST-006).</param>
    public async Task<Error?> CheckGuestLimitAsync(
        Tenant tenant,
        Guid customerId,
        DateTime startUtc,
        Guid? ignoreAppointmentId,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var limit = tenant.BookingPolicy.MaxGuestBookingsPerDay;
        if (limit == 0)
        {
            return BookingErrors.GuestBookingDisabled;
        }

        var timeZone = TimeZoneOf(tenant);
        var date = LocalDateOf(tenant, startUtc);
        var dayStartUtc = LocalTime.BoundaryToUtc(date.ToDateTime(TimeOnly.MinValue), timeZone);
        var nextDayStartUtc = LocalTime.BoundaryToUtc(date.AddDays(1).ToDateTime(TimeOnly.MinValue), timeZone);
        var held = await appointments.CountActiveForCustomerAsync(
            customerId, dayStartUtc, nextDayStartUtc, nowUtc, ignoreAppointmentId, cancellationToken);

        return held >= limit ? BookingErrors.RegistrationRequired : null;
    }

    /// <summary>
    /// Whether the staff member can take an appointment at <paramref name="startUtc"/>, or the rule it breaks
    /// (BKG-001–BKG-007). Run it under the lock, so the answer holds until the transaction ends (BKG-009).
    /// </summary>
    /// <param name="ignoreAppointmentId">An appointment being moved, which doesn't block its own new time (BKG-012).</param>
    public async Task<Error?> CheckAsync(
        Tenant tenant,
        StaffMember staffMember,
        TimeSpan duration,
        TimeSpan buffer,
        DateTime startUtc,
        Guid? ignoreAppointmentId,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var blockedUntilUtc = startUtc + duration + buffer;
        var exceptions = await timeOff.ListOverlappingAsync(staffMember.Id, startUtc, blockedUntilUtc, cancellationToken);
        var others = await appointments.ListActiveOverlappingAsync(staffMember.Id, startUtc, blockedUntilUtc, nowUtc, cancellationToken);

        return Availability.CheckBooking(new BookingCheck(
            startUtc,
            TimeZoneOf(tenant),
            [.. staffMember.WorkingHours.Select(hours => hours.ToRange())],
            duration,
            buffer,
            tenant.BookingPolicy,
            [.. exceptions.Select(exception => new BusyPeriod(exception.StartUtc, exception.EndUtc))],
            [.. others.Where(other => other.Id != ignoreAppointmentId).Select(other => new BusyPeriod(other.StartUtc, other.BlockedUntilUtc))],
            nowUtc));
    }
}
