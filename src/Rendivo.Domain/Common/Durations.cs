namespace Rendivo.Domain.Common;

/// <summary>Checks for durations, which Rendivo keeps in whole minutes.</summary>
public static class Durations
{
    public static bool IsWholeMinutes(TimeSpan duration) => duration.Ticks % TimeSpan.TicksPerMinute == 0;

    /// <summary>In words, in the largest whole unit: "2 hours", "90 minutes", "60 days".</summary>
    public static string Describe(TimeSpan duration)
    {
        static string Plural(long count, string unit) => count == 1 ? $"1 {unit}" : $"{count} {unit}s";

        if (duration.Ticks % TimeSpan.TicksPerDay == 0 && duration > TimeSpan.Zero)
        {
            return Plural((long)duration.TotalDays, "day");
        }

        if (duration.Ticks % TimeSpan.TicksPerHour == 0)
        {
            return Plural((long)duration.TotalHours, "hour");
        }

        return Plural((long)duration.TotalMinutes, "minute");
    }

    /// <exception cref="ArgumentOutOfRangeException">Not whole minutes from <paramref name="min"/> to <paramref name="max"/>.</exception>
    public static void EnsureWholeMinutesBetween(TimeSpan value, TimeSpan min, TimeSpan max, string paramName)
    {
        if (value < min || value > max || !IsWholeMinutes(value))
        {
            throw new ArgumentOutOfRangeException(paramName, value, $"Must be whole minutes from {min} to {max}.");
        }
    }
}
