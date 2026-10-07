using System.Globalization;
using Rendivo.Domain.Staff;

namespace Rendivo.Application.Staff;

/// <param name="HasAccount">Whether the staff member can sign in (AUTH-011).</param>
/// <param name="ServiceIds">The services they offer (SVC-006).</param>
public sealed record StaffMemberResponse(Guid Id, string DisplayName, bool IsActive, bool HasAccount, IReadOnlyList<Guid> ServiceIds)
{
    internal static StaffMemberResponse From(StaffMember staffMember) => new(
        staffMember.Id,
        staffMember.DisplayName,
        staffMember.IsActive,
        staffMember.UserId is not null,
        [.. staffMember.Services.Select(assignment => assignment.ServiceId).Order()]);
}

/// <summary>A staff member's weekly hours in the tenant's local time, by day and start.</summary>
public sealed record WorkingHoursResponse(Guid StaffMemberId, IReadOnlyList<WorkingHoursRangeResponse> Ranges)
{
    internal static WorkingHoursResponse From(StaffMember staffMember) => new(
        staffMember.Id,
        [
            .. staffMember.WorkingHours
                .OrderBy(hours => hours.DayOfWeek)
                .ThenBy(hours => hours.StartLocal)
                .Select(hours => new WorkingHoursRangeResponse(
                    hours.DayOfWeek, WorkingHoursTime.Format(hours.StartLocal), WorkingHoursTime.Format(hours.EndLocal))),
        ]);
}

/// <param name="Start">Local time as <c>HH:mm</c>.</param>
/// <param name="End">Local time as <c>HH:mm</c>, later than <paramref name="Start"/>.</param>
public sealed record WorkingHoursRangeResponse(DayOfWeek DayOfWeek, string Start, string End);

public sealed record TimeOffResponse(Guid Id, Guid StaffMemberId, DateTime StartUtc, DateTime EndUtc, string? Reason)
{
    internal static TimeOffResponse From(ScheduleException timeOff) =>
        new(timeOff.Id, timeOff.StaffMemberId, timeOff.StartUtc, timeOff.EndUtc, timeOff.Reason);
}

/// <param name="Code">The one-time code. It's shown only now; give it to the staff member.</param>
public sealed record StaffInvitationResponse(Guid StaffMemberId, string Code, DateTime ExpiresAtUtc);

/// <summary>Working hours are written as 24-hour <c>HH:mm</c> times in requests and responses.</summary>
internal static class WorkingHoursTime
{
    public const string Format24Hour = "HH:mm";

    public static bool TryParse(string? value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value, Format24Hour, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    public static string Format(TimeOnly time) => time.ToString(Format24Hour, CultureInfo.InvariantCulture);
}
