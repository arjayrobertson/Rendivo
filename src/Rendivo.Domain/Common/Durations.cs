namespace Rendivo.Domain.Common;

/// <summary>Checks for durations, which Rendivo keeps in whole minutes.</summary>
public static class Durations
{
    public static bool IsWholeMinutes(TimeSpan duration) => duration.Ticks % TimeSpan.TicksPerMinute == 0;

    /// <exception cref="ArgumentOutOfRangeException">Not whole minutes from <paramref name="min"/> to <paramref name="max"/>.</exception>
    public static void EnsureWholeMinutesBetween(TimeSpan value, TimeSpan min, TimeSpan max, string paramName)
    {
        if (value < min || value > max || !IsWholeMinutes(value))
        {
            throw new ArgumentOutOfRangeException(paramName, value, $"Must be whole minutes from {min} to {max}.");
        }
    }
}
