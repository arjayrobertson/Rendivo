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
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;
using Rendivo.Domain.Users;
using Rendivo.Domain.Verification;
using Rendivo.Infrastructure.Outbox;

namespace Rendivo.Infrastructure.Database;

/// <summary>
/// The Rendivo database. Every tenant-owned entity (<see cref="ITenantOwned"/>) gets a query filter that limits
/// queries to the current tenant (TEN-003), and saving refuses changes to another tenant's records (TEN-005).
/// </summary>
public sealed class RendivoDbContext(DbContextOptions<RendivoDbContext> options, ITenantContext tenantContext)
    : DbContext(options), IUnitOfWork
{
    /// <summary>The name of the tenant query filter, for the few queries that must cross tenants on purpose.</summary>
    public const string TenantFilter = "Tenant";

    private static readonly PropertyInfo CurrentTenantIdProperty =
        typeof(RendivoDbContext).GetProperty(nameof(CurrentTenantId), BindingFlags.Instance | BindingFlags.NonPublic)!;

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

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    // The query filter reads this each time a query runs, so it sees the tenant even when the tenant is resolved
    // after this context was created (public routes resolve it from the slug). No tenant matches no rows.
    private Guid? CurrentTenantId => tenantContext.TenantId;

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
        var result = await work(cancellationToken);
        if (result.IsSuccess)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsureChangesStayInTenant();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnsureChangesStayInTenant();
        try
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ConcurrencyConflictException("A changed record was changed by another request since it was read.", exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw new UniqueConstraintException("A unique index rejected the change.", exception);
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
            if (entityType.ClrType.IsAssignableTo(typeof(ITenantOwned)))
            {
                modelBuilder.Entity(entityType.ClrType).HasQueryFilter(TenantFilter, TenantFilterFor(entityType.ClrType));
            }
        }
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
        var currentTenantId = tenantContext.TenantId;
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
}
