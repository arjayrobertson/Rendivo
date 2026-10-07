namespace Rendivo.Domain.Staff;

/// <summary>
/// One range of a staff member's weekly hours, in the tenant's local time (SCH-001). It starts and ends on the same
/// day (SCH-003) at whole minutes, and covers <c>[Start, End)</c>, so 09:00–12:00 and 12:00–13:00 don't overlap.
/// </summary>
public sealed record WorkingHoursRange
{
    /// <exception cref="ArgumentException">The range doesn't end after it starts, or isn't whole minutes.</exception>
    public WorkingHoursRange(DayOfWeek day, TimeOnly start, TimeOnly end)
    {
        if (!Enum.IsDefined(day))
        {
            throw new ArgumentOutOfRangeException(nameof(day), day, "Not a day of the week.");
        }

        if (!IsWholeMinute(start) || !IsWholeMinute(end))
        {
            throw new ArgumentException("Working hours start and end at whole minutes.");
        }

        if (end <= start)
        {
            throw new ArgumentException("A range must end after it starts, on the same day (SCH-003).");
        }

        Day = day;
        Start = start;
        End = end;
    }

    public DayOfWeek Day { get; }

    public TimeOnly Start { get; }

    public TimeOnly End { get; }

    public bool Overlaps(WorkingHoursRange other) => Day == other.Day && Start < other.End && other.Start < End;

    private static bool IsWholeMinute(TimeOnly time) => time.Ticks % TimeSpan.TicksPerMinute == 0;
}
