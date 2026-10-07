namespace Rendivo.Domain.Scheduling;

/// <summary>Converts a tenant's local wall-clock times to UTC instants, around daylight saving changes (TIME-003).</summary>
public static class LocalTime
{
    /// <summary>
    /// The instant a local time happens, or null if it doesn't exist because the clocks skip it. A local time that
    /// happens twice, when the clocks go back, gives its first occurrence.
    /// </summary>
    public static DateTime? ToUtc(DateTime localTime, TimeZoneInfo timeZone)
    {
        var local = DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified);
        if (timeZone.IsInvalidTime(local))
        {
            return null;
        }

        if (timeZone.IsAmbiguousTime(local))
        {
            // The first occurrence is the earlier instant: the one with the larger UTC offset.
            var offset = timeZone.GetAmbiguousTimeOffsets(local).Max();
            return DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, timeZone);
    }

    /// <summary>
    /// The instant a boundary such as the end of working hours falls at. A boundary inside skipped time falls where
    /// the clocks land.
    /// </summary>
    public static DateTime BoundaryToUtc(DateTime localTime, TimeZoneInfo timeZone)
    {
        var local = DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified);
        while (timeZone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        return ToUtc(local, timeZone)!.Value;
    }
}
