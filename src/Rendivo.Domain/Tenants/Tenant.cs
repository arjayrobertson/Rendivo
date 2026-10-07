using Rendivo.Domain.Common;

namespace Rendivo.Domain.Tenants;

/// <summary>One business using Rendivo. All of its data is isolated from other tenants.</summary>
public sealed class Tenant : Entity
{
    public const int NameMaxLength = 100;

    private Tenant(Guid id, string name, Slug slug, string timeZoneId, DateTime createdAtUtc)
        : base(id)
    {
        Name = name;
        Slug = slug;
        TimeZoneId = timeZoneId;
        BookingPolicy = BookingPolicy.Default;
        Status = TenantStatus.Active;
        CreatedAtUtc = createdAtUtc;
    }

    // For EF Core.
    private Tenant()
    {
        Name = null!;
        Slug = null!;
        TimeZoneId = null!;
        BookingPolicy = null!;
    }

    public string Name { get; private set; }

    /// <summary>Chosen at registration and unique across Rendivo (TEN-002). It can't be changed in Phase 1.</summary>
    public Slug Slug { get; private set; }

    /// <summary>IANA time zone ID, for example <c>Asia/Manila</c> (TIME-002).</summary>
    public string TimeZoneId { get; private set; }

    public BookingPolicy BookingPolicy { get; private set; }

    public TenantStatus Status { get; private set; }

    /// <summary>When the tenant was suspended, or null while it's active.</summary>
    public DateTime? SuspendedAtUtc { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public bool IsSuspended => Status == TenantStatus.Suspended;

    /// <summary>A new, active tenant with the default booking policy (§ 4). Its owner is added as a membership (TEN-001).</summary>
    public static Tenant Register(string name, Slug slug, string timeZoneId, DateTime nowUtc) =>
        new(NewId(), ValidName(name), slug, ValidTimeZone(timeZoneId), nowUtc);

    /// <summary>
    /// Changes the settings in § 4. They apply to bookings and changes made afterwards; existing appointments
    /// aren't re-checked.
    /// </summary>
    public void UpdateSettings(string name, string timeZoneId, BookingPolicy bookingPolicy)
    {
        Name = ValidName(name);
        TimeZoneId = ValidTimeZone(timeZoneId);
        BookingPolicy = bookingPolicy;
    }

    /// <summary>Stops public endpoints and new bookings; data is kept (TEN-004). Suspending again has no effect.</summary>
    public void Suspend(DateTime nowUtc)
    {
        if (IsSuspended)
        {
            return;
        }

        Status = TenantStatus.Suspended;
        SuspendedAtUtc = nowUtc;
    }

    /// <summary>Makes a suspended tenant active again. Reactivating an active tenant has no effect.</summary>
    public void Reactivate()
    {
        Status = TenantStatus.Active;
        SuspendedAtUtc = null;
    }

    private static string ValidName(string name)
    {
        var trimmed = name.Trim();
        ArgumentException.ThrowIfNullOrEmpty(trimmed, nameof(name));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, NameMaxLength, nameof(name));
        return trimmed;
    }

    private static string ValidTimeZone(string timeZoneId) =>
        TimeZones.IsValidId(timeZoneId)
            ? timeZoneId
            : throw new ArgumentException($"'{timeZoneId}' isn't an IANA time zone ID.", nameof(timeZoneId));
}
