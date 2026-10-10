using System.Data;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Catalog;
using Rendivo.Domain.Common;
using Rendivo.Domain.Customers;
using Rendivo.Domain.Payments;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;
using Rendivo.Domain.Users;
using Rendivo.Domain.Verification;
using Rendivo.Infrastructure.Caching;
using Rendivo.Infrastructure.Outbox;

namespace Rendivo.Infrastructure.Database;

/// <summary>
/// The Rendivo database. Every tenant-owned entity (<see cref="ITenantOwned"/>) gets a query filter that limits
/// queries to the current tenant (TEN-003), and saving refuses changes to another tenant's records (TEN-005).
/// </summary>
/// <remarks>
/// Saving also moves the domain events of the entities saved into the outbox, in the same transaction (HIS-002), when
/// the context has a <see cref="DomainEventOutbox"/>: contexts created outside dependency injection, as in tests, don't.
/// Once the changes are committed, it clears the availability snapshots they made stale (AVL-008).
/// </remarks>
public sealed class RendivoDbContext : DbContext, IUnitOfWork
{
    /// <summary>The name of the tenant query filter, for the few queries that must cross tenants on purpose.</summary>
    public const string TenantFilter = "Tenant";

    private static readonly PropertyInfo CurrentTenantIdProperty =
        typeof(RendivoDbContext).GetProperty(nameof(CurrentTenantId), BindingFlags.Instance | BindingFlags.NonPublic)!;

    private readonly ITenantContext _tenantContext;
    private readonly DomainEventOutbox? _domainEvents;
    private readonly CacheInvalidation? _cacheInvalidation;

    public RendivoDbContext(DbContextOptions<RendivoDbContext> options, ITenantContext tenantContext)
        : this(options, tenantContext, domainEvents: null, cacheInvalidation: null)
    {
    }

    internal RendivoDbContext(
        DbContextOptions<RendivoDbContext> options,
        ITenantContext tenantContext,
        DomainEventOutbox? domainEvents,
        CacheInvalidation? cacheInvalidation)
        : base(options)
    {
        _tenantContext = tenantContext;
        _domainEvents = domainEvents;
        _cacheInvalidation = cacheInvalidation;
    }

    public DbSet<Tenant> Tenants => Set<Tenant>();

    public DbSet<User> Users => Set<User>();

    public DbSet<TenantMembership> TenantMemberships => Set<TenantMembership>();

    public DbSet<Service> Services => Set<Service>();

    public DbSet<StaffMember> StaffMembers => Set<StaffMember>();

    public DbSet<ScheduleException> ScheduleExceptions => Set<ScheduleException>();

    public DbSet<StaffInvitation> StaffInvitations => Set<StaffInvitation>();

    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<Appointment> Appointments => Set<Appointment>();

    public DbSet<VerificationCode> VerificationCodes => Set<VerificationCode>();

    public DbSet<AppointmentHistoryEntry> AppointmentHistory => Set<AppointmentHistoryEntry>();

    public DbSet<AppointmentReminder> AppointmentReminders => Set<AppointmentReminder>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    // The query filter reads this each time a query runs, so it sees the tenant even when the tenant is resolved
    // after this context was created (public routes resolve it from the slug). No tenant matches no rows.
    private Guid? CurrentTenantId => _tenantContext.TenantId;

    async Task IUnitOfWork.SaveChangesAsync(CancellationToken cancellationToken) =>
        await SaveChangesAsync(cancellationToken);

    async Task<Result<T>> IUnitOfWork.InTransactionAsync<T>(
        Func<CancellationToken, Task<Result<T>>> work,
        CancellationToken cancellationToken)
    {
        if (Database.CurrentTransaction is not null)
        {
            return await work(cancellationToken);
        }

        // Disposing without committing rolls back, including when the work throws.
        await using var transaction = await Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            var result = await work(cancellationToken);
            if (!result.IsSuccess)
            {
                _cacheInvalidation?.RolledBack();
                return result;
            }

            await transaction.CommitAsync(cancellationToken);
            if (_cacheInvalidation is not null)
            {
                await _cacheInvalidation.CommittedAsync();
            }

            return result;
        }
        catch
        {
            _cacheInvalidation?.RolledBack();
            throw;
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsureChangesStayInTenant();
        var events = AddDomainEventsToOutbox();
        var staleTags = CacheTags.OfChanges(ChangeTracker).ToList();
        try
        {
            var saved = base.SaveChanges(acceptAllChangesOnSuccess);
            events.Saved();
            CachesSavedAsync(staleTags).GetAwaiter().GetResult();
            return saved;
        }
        catch
        {
            events.NotSaved();
            throw;
        }
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnsureChangesStayInTenant();
        var events = AddDomainEventsToOutbox();
        var staleTags = CacheTags.OfChanges(ChangeTracker).ToList();
        try
        {
            var saved = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            events.Saved();
            await CachesSavedAsync(staleTags);
            return saved;
        }
        catch (DbUpdateConcurrencyException exception)
        {
            events.NotSaved();
            throw new ConcurrencyConflictException("A changed record was changed by another request since it was read.", exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            events.NotSaved();
            throw new UniqueConstraintException("A unique index rejected the change.", exception);
        }
        catch
        {
            events.NotSaved();
            throw;
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // TIME-001: instants are stored in UTC and come back marked as UTC.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<TenantRole>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<TenantStatus>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<OutboxMessageStatus>().HaveConversion<string>().HaveMaxLength(20);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(RendivoDbContext).Assembly);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (entityType.ClrType.IsAssignableTo(typeof(Entity)))
            {
                modelBuilder.Entity(entityType.ClrType).Ignore(nameof(Entity.DomainEvents));
            }

            if (entityType.ClrType.IsAssignableTo(typeof(ITenantOwned)))
            {
                modelBuilder.Entity(entityType.ClrType).HasQueryFilter(TenantFilter, TenantFilterFor(entityType.ClrType));
            }
        }
    }

    // AVL-008: snapshots are cleared once the changes are committed, now or when their transaction commits.
    private Task CachesSavedAsync(IReadOnlyList<string> staleTags)
    {
        if (_cacheInvalidation is null || staleTags.Count == 0)
        {
            return Task.CompletedTask;
        }

        _cacheInvalidation.Saved(staleTags);
        return Database.CurrentTransaction is null ? _cacheInvalidation.CommittedAsync() : Task.CompletedTask;
    }

    // HIS-002: the events are saved with the change that raised them, and stay on their entities until it is saved.
    private DomainEventsBeingSaved AddDomainEventsToOutbox()
    {
        if (_domainEvents is null)
        {
            return DomainEventsBeingSaved.None;
        }

        var raisers = ChangeTracker.Entries<Entity>()
            .Where(entry => entry.State != EntityState.Detached && entry.Entity.DomainEvents.Count > 0)
            .Select(entry => entry.Entity)
            .ToList();
        var messages = raisers.SelectMany(entity => entity.DomainEvents).Select(_domainEvents.ToMessage).ToList();
        OutboxMessages.AddRange(messages);

        return new DomainEventsBeingSaved(this, raisers, messages);
    }

    // entity => entity.TenantId == this.CurrentTenantId
    private LambdaExpression TenantFilterFor(Type entityType)
    {
        var entity = Expression.Parameter(entityType, "entity");
        var tenantId = Expression.Convert(Expression.Property(entity, nameof(ITenantOwned.TenantId)), typeof(Guid?));
        var currentTenantId = Expression.Property(Expression.Constant(this), CurrentTenantIdProperty);

        return Expression.Lambda(Expression.Equal(tenantId, currentTenantId), entity);
    }

    // Tenant-owned records may only be written for the current tenant, or for a tenant created in the same save
    // (registering a business adds its owner's membership before anyone acts in it).
    private void EnsureChangesStayInTenant()
    {
        var currentTenantId = _tenantContext.TenantId;
        var newTenantIds = ChangeTracker.Entries<Tenant>()
            .Where(entry => entry.State == EntityState.Added)
            .Select(entry => entry.Entity.Id)
            .ToHashSet();

        foreach (var entry in ChangeTracker.Entries<ITenantOwned>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
            {
                continue;
            }

            var tenantId = entry.Entity.TenantId;
            if (tenantId != currentTenantId && !newTenantIds.Contains(tenantId))
            {
                throw new InvalidOperationException(
                    $"Refusing to save a {entry.Metadata.ClrType.Name} of tenant {tenantId} while acting in "
                    + $"{currentTenantId?.ToString() ?? "no tenant"} (TEN-005).");
            }
        }
    }

    private sealed class DomainEventsBeingSaved(RendivoDbContext db, IReadOnlyList<Entity> raisers, IReadOnlyList<OutboxMessage> messages)
    {
        public static readonly DomainEventsBeingSaved None = new(null!, [], []);

        public void Saved()
        {
            foreach (var entity in raisers)
            {
                entity.ClearDomainEvents();
            }
        }

        // The events stay on their entities for a later save; their messages go.
        public void NotSaved()
        {
            foreach (var message in messages)
            {
                db.Entry(message).State = EntityState.Detached;
            }
        }
    }
}
