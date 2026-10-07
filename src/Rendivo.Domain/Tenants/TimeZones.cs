namespace Rendivo.Domain.Tenants;

/// <summary>Tenant time zones, identified by IANA ID (TIME-002).</summary>
public static class TimeZones
{
    /// <summary>The time zone of a tenant that doesn't choose one.</summary>
    public const string Default = "Asia/Manila";

    public const int MaxIdLength = 64;

    /// <summary>
    /// Whether <paramref name="id"/> is an IANA time zone ID that this system can load, such as <c>Asia/Manila</c>.
    /// Windows IDs such as <c>Singapore Standard Time</c> are rejected, so stored IDs work on every platform.
    /// </summary>
    public static bool IsValidId(string? id) =>
        !string.IsNullOrWhiteSpace(id)
        && id.Length <= MaxIdLength
        && TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out _)
        && TimeZoneInfo.TryFindSystemTimeZoneById(id, out _);
}
