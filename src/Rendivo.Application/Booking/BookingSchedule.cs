using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Staff;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Common;
using Rendivo.Domain.Scheduling;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Booking;

/// <summary>Locks and checks a staff member's schedule for a booking or a reschedule.</summary>
internal sealed class BookingSchedule(
    IScheduleLock scheduleLock,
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

    public Task LockAsync(IEnumerable<StaffDay> days, CancellationToken cancellationToken) =>
        scheduleLock.LockStaffDaysAsync(days, cancellationToken);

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
