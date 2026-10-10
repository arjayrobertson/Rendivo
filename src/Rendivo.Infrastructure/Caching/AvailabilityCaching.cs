using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Options;
using Rendivo.Application.Scheduling;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Catalog;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;

namespace Rendivo.Infrastructure.Caching;

/// <summary>The <c>Availability</c> configuration section (AVL-008).</summary>
public sealed class AvailabilityCacheOptions
{
    public const string SectionName = "Availability";

    /// <summary>
    /// How long a snapshot is kept. Changes clear it at once on the instance that saves them; other instances keep
    /// theirs this long at most. Zero turns caching off.
    /// </summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// The tags availability snapshots carry, so a change clears every snapshot that read the changed record
/// (decision #97).
/// </summary>
internal static class CacheTags
{
    public static string Tenant(Guid tenantId) => $"tenant:{tenantId:N}";

    public static string Service(Guid serviceId) => $"service:{serviceId:N}";

    public static string Staff(Guid staffMemberId) => $"staff:{staffMemberId:N}";

    /// <summary>The tags of the snapshots that the changes about to be saved make stale.</summary>
    public static IEnumerable<string> OfChanges(ChangeTracker changes) =>
        changes.Entries()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .SelectMany(Of)
            .Distinct();

    private static IEnumerable<string> Of(EntityEntry entry) => entry.Entity switch
    {
        Tenant tenant => [Tenant(tenant.Id)],
        Service service => [Service(service.Id)],
        StaffMember staffMember => [Staff(staffMember.Id)],
        StaffService assignment => [Staff(assignment.StaffMemberId)],
        WorkingHours hours => [Staff(hours.StaffMemberId)],
        ScheduleException timeOff => [Staff(timeOff.StaffMemberId)],

        // A reschedule may move it to another staff member: both schedules change.
        Appointment appointment when entry.State == EntityState.Modified =>
            [Staff(appointment.StaffMemberId), Staff(entry.Property(nameof(Appointment.StaffMemberId)).OriginalValue is Guid before ? before : appointment.StaffMemberId)],
        Appointment appointment => [Staff(appointment.StaffMemberId)],
        _ => [],
    };
}

/// <summary>Availability snapshots in <see cref="HybridCache"/>, kept in memory by each instance.</summary>
internal sealed class HybridAvailabilityCache(HybridCache cache, IOptions<AvailabilityCacheOptions> options) : IAvailabilityCache
{
    public async ValueTask<AvailabilitySnapshot> GetOrLoadAsync(
        AvailabilityKey key,
        Func<CancellationToken, Task<AvailabilitySnapshot>> load,
        CancellationToken cancellationToken)
    {
        var lifetime = options.Value.CacheDuration;
        if (lifetime <= TimeSpan.Zero)
        {
            return await load(cancellationToken);
        }

        // HybridCache may run the loader without the caller's execution context. It reads through the caller's scope,
        // so it runs in that context: its database commands stay in the request's trace, and see its HttpContext.
        return await cache.GetOrCreateAsync(
            $"availability:{key.TenantId:N}:{key.ServiceId:N}:{key.StaffMemberId:N}:{key.Date:yyyy-MM-dd}",
            (Load: load, Context: ExecutionContext.Capture()),
            static async (state, token) => await InContext(state.Context, state.Load, token),
            new HybridCacheEntryOptions { Expiration = lifetime, LocalCacheExpiration = lifetime },
            [CacheTags.Tenant(key.TenantId), CacheTags.Service(key.ServiceId), CacheTags.Staff(key.StaffMemberId)],
            cancellationToken);
    }

    private static Task<AvailabilitySnapshot> InContext(
        ExecutionContext? context,
        Func<CancellationToken, Task<AvailabilitySnapshot>> load,
        CancellationToken cancellationToken)
    {
        if (context is null)
        {
            return load(cancellationToken);
        }

        // An async method started inside Run keeps the context for its continuations.
        Task<AvailabilitySnapshot>? loading = null;
        ExecutionContext.Run(context, _ => loading = load(cancellationToken), null);
        return loading!;
    }
}

/// <summary>
/// Clears the snapshots a scope's saved changes made stale, once they're committed: straight after a save, or after
/// the transaction it was part of commits. Cleared earlier, a request could cache the old data again before the commit.
/// </summary>
internal sealed class CacheInvalidation(HybridCache cache)
{
    private readonly HashSet<string> _pending = [];

    public void Saved(IEnumerable<string> tags) => _pending.UnionWith(tags);

    public async Task CommittedAsync()
    {
        if (_pending.Count == 0)
        {
            return;
        }

        string[] tags = [.. _pending];
        _pending.Clear();

        // Not cancellable: the change is committed, so its stale snapshots must go.
        await cache.RemoveByTagAsync(tags, CancellationToken.None);
    }

    public void RolledBack() => _pending.Clear();
}
