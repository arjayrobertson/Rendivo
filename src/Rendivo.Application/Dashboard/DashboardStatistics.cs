using FluentValidation;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Application.Booking;
using Rendivo.Application.Staff;
using Rendivo.Application.Tenants;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Common;
using Rendivo.Domain.Scheduling;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Dashboard;

/// <summary>
/// The business's statistics for the local dates <c>From</c> to <c>To</c>, for owners (F-025, DSH-001). Without them,
/// the 30 days ending today; with one, the 30 days it starts or ends.
/// </summary>
public sealed record GetDashboardQuery(DateOnly? From, DateOnly? To) : IQuery<DashboardResponse>;

/// <param name="TimeZoneId">The business's time zone, in which the dates are.</param>
public sealed record DashboardResponse(
    string TimeZoneId,
    DateOnly From,
    DateOnly To,
    DashboardTotals Totals,
    IReadOnlyList<DashboardDay> Days,
    IReadOnlyList<DashboardStaffMember> Staff);

/// <param name="Booked">Confirmed, completed, and no-show appointments (DSH-002).</param>
/// <param name="Pending">Bookings waiting for their code, not counted as booked.</param>
/// <param name="NoShowRate">No-shows out of completed appointments and no-shows, from 0 to 1; none without either.</param>
/// <param name="CompletedRevenue">The prices, as booked, of completed appointments, in PHP.</param>
public sealed record DashboardTotals(
    int Booked,
    int Pending,
    int Completed,
    int NoShows,
    int Cancelled,
    int LateCancellations,
    int Expired,
    decimal? NoShowRate,
    decimal CompletedRevenue);

/// <summary>One local date, every date in the period included.</summary>
public sealed record DashboardDay(DateOnly Date, int Booked, int Completed, int NoShows, int Cancelled);

/// <param name="BookedHours">The length of their booked appointments, without buffers.</param>
public sealed record DashboardStaffMember(Guid StaffMemberId, string DisplayName, int Booked, decimal BookedHours, int Completed, int NoShows);

/// <summary>What the statistics need of one appointment.</summary>
public sealed record AppointmentFact(
    Guid StaffMemberId,
    DateTime StartUtc,
    DateTime EndUtc,
    AppointmentStatus Status,
    bool IsLateCancellation,
    decimal Price);

internal sealed class GetDashboardQueryValidator : AbstractValidator<GetDashboardQuery>
{
    public const int MaxDays = 366;

    public GetDashboardQueryValidator() =>
        RuleFor(query => query.To)
            .Must((query, to) => to >= query.From && to!.Value.DayNumber - query.From!.Value.DayNumber < MaxDays)
            .WithMessage($"End on or after the start, at most {MaxDays} days in all.")
            .When(query => query.From is not null && query.To is not null);
}

internal sealed class GetDashboardQueryHandler(
    ITenantContext tenantContext,
    ITenantRepository tenants,
    IStaffMemberRepository staff,
    IAppointmentRepository appointments,
    TimeProvider timeProvider) : IQueryHandler<GetDashboardQuery, DashboardResponse>
{
    public const int DefaultDays = 30;

    public async Task<Result<DashboardResponse>> Handle(GetDashboardQuery query, CancellationToken cancellationToken)
    {
        var tenant = await tenants.GetByIdAsync(tenantContext.RequiredTenantId(), cancellationToken);
        if (tenant is null)
        {
            return TenantErrors.NotFound;
        }

        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(tenant.TimeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(timeProvider.GetUtcNow().UtcDateTime, timeZone));
        var (from, to) = (query.From, query.To) switch
        {
            ({ } start, { } end) => (start, end),
            ({ } start, null) => (start, start.AddDays(DefaultDays - 1)),
            (null, { } end) => (end.AddDays(1 - DefaultDays), end),
            _ => (today.AddDays(1 - DefaultDays), today),
        };

        var fromUtc = LocalTime.BoundaryToUtc(from.ToDateTime(TimeOnly.MinValue), timeZone);
        var toUtc = LocalTime.BoundaryToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), timeZone);
        var booked = await appointments.ListAsync(fromUtc, toUtc, staffMemberId: null, cancellationToken);
        var names = (await staff.ListAsync(cancellationToken)).ToDictionary(member => member.Id, member => member.DisplayName);

        var facts = booked.Select(appointment => new AppointmentFact(
            appointment.StaffMemberId,
            appointment.StartUtc,
            appointment.EndUtc,
            appointment.Status,
            appointment.IsLateCancellation,
            appointment.PriceAtBooking));
        return DashboardCalculator.Compute(facts, names, from, to, timeZone) with { TimeZoneId = tenant.TimeZoneId };
    }
}

/// <summary>The statistics of DSH-001 to DSH-003, from the appointments of a period.</summary>
internal static class DashboardCalculator
{
    public static DashboardResponse Compute(
        IEnumerable<AppointmentFact> appointments,
        IReadOnlyDictionary<Guid, string> staffNames,
        DateOnly from,
        DateOnly to,
        TimeZoneInfo timeZone)
    {
        // Each appointment counts on the local date it starts (DSH-001).
        var inPeriod = appointments
            .Select(appointment => (Appointment: appointment, Date: DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(appointment.StartUtc, timeZone))))
            .Where(item => item.Date >= from && item.Date <= to)
            .ToList();
        var all = inPeriod.Select(item => item.Appointment).ToList();

        var completed = all.Count(appointment => appointment.Status == AppointmentStatus.Completed);
        var noShows = all.Count(appointment => appointment.Status == AppointmentStatus.NoShow);
        var totals = new DashboardTotals(
            Booked: all.Count(IsBooked),
            Pending: all.Count(appointment => appointment.Status == AppointmentStatus.Pending),
            Completed: completed,
            NoShows: noShows,
            Cancelled: all.Count(appointment => appointment.Status == AppointmentStatus.Cancelled),
            LateCancellations: all.Count(appointment => appointment.Status == AppointmentStatus.Cancelled && appointment.IsLateCancellation),
            Expired: all.Count(appointment => appointment.Status == AppointmentStatus.Expired),
            NoShowRate: completed + noShows == 0 ? null : Math.Round((decimal)noShows / (completed + noShows), 3),
            CompletedRevenue: all.Where(appointment => appointment.Status == AppointmentStatus.Completed).Sum(appointment => appointment.Price));

        var byDate = inPeriod.ToLookup(item => item.Date, item => item.Appointment);
        var days = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1)
            .Select(offset => from.AddDays(offset))
            .Select(date => new DashboardDay(
                date,
                byDate[date].Count(IsBooked),
                byDate[date].Count(appointment => appointment.Status == AppointmentStatus.Completed),
                byDate[date].Count(appointment => appointment.Status == AppointmentStatus.NoShow),
                byDate[date].Count(appointment => appointment.Status == AppointmentStatus.Cancelled)))
            .ToList();

        // The busiest first (DSH-003).
        var staff = all.Where(IsBooked)
            .GroupBy(appointment => appointment.StaffMemberId)
            .Select(group => new DashboardStaffMember(
                group.Key,
                staffNames.GetValueOrDefault(group.Key, string.Empty),
                group.Count(),
                Math.Round((decimal)group.Sum(appointment => (appointment.EndUtc - appointment.StartUtc).TotalHours), 2),
                group.Count(appointment => appointment.Status == AppointmentStatus.Completed),
                group.Count(appointment => appointment.Status == AppointmentStatus.NoShow)))
            .OrderByDescending(member => member.BookedHours)
            .ThenByDescending(member => member.Booked)
            .ThenBy(member => member.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(member => member.StaffMemberId)
            .ToList();

        return new DashboardResponse(timeZone.Id, from, to, totals, days, staff);
    }

    // DSH-002: booked means it took place or is to take place; pending, cancelled, and expired bookings don't count.
    private static bool IsBooked(AppointmentFact appointment) =>
        appointment.Status is AppointmentStatus.Confirmed or AppointmentStatus.Completed or AppointmentStatus.NoShow;
}
