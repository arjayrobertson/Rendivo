using Microsoft.EntityFrameworkCore;
using Rendivo.Application.Tenants;
using Rendivo.Application.Users;
using Rendivo.Domain.Tenants;
using Rendivo.Domain.Users;

namespace Rendivo.Infrastructure.Database;

internal sealed class TenantRepository(RendivoDbContext db) : ITenantRepository
{
    public Task<Tenant?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.Tenants.SingleOrDefaultAsync(tenant => tenant.Id == id, cancellationToken);

    public Task<Tenant?> GetBySlugAsync(Slug slug, CancellationToken cancellationToken) =>
        db.Tenants.SingleOrDefaultAsync(tenant => tenant.Slug == slug, cancellationToken);

    public Task<bool> SlugExistsAsync(Slug slug, CancellationToken cancellationToken) =>
        db.Tenants.AnyAsync(tenant => tenant.Slug == slug, cancellationToken);

    public void Add(Tenant tenant) => db.Tenants.Add(tenant);
}

internal sealed class TenantMembershipRepository(RendivoDbContext db) : ITenantMembershipRepository
{
    public void Add(TenantMembership membership) => db.TenantMemberships.Add(membership);

    public Task<TenantMembership?> GetInCurrentTenantAsync(Guid userId, CancellationToken cancellationToken) =>
        db.TenantMemberships.SingleOrDefaultAsync(membership => membership.UserId == userId, cancellationToken);

    public async Task<IReadOnlyList<MembershipSummary>> ListForUserAcrossTenantsAsync(Guid userId, CancellationToken cancellationToken)
    {
        // The only query that turns off the tenant filter: one user's own memberships, for sign-in (AUTH-003).
        var rows = await db.TenantMemberships
            .IgnoreQueryFilters([RendivoDbContext.TenantFilter])
            .Where(membership => membership.UserId == userId)
            .Join(
                db.Tenants,
                membership => membership.TenantId,
                tenant => tenant.Id,
                (membership, tenant) => new { tenant.Id, tenant.Slug, tenant.Name, membership.Role, membership.CreatedAtUtc })
            .OrderBy(row => row.CreatedAtUtc)
            .ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);

        return [.. rows.Select(row => new MembershipSummary(row.Id, row.Slug.Value, row.Name, row.Role))];
    }
}

internal sealed class UserRepository(RendivoDbContext db) : IUserRepository
{
    public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.Users.SingleOrDefaultAsync(user => user.Id == id, cancellationToken);

    public Task<User?> GetByEmailAsync(EmailAddress email, CancellationToken cancellationToken) =>
        db.Users.SingleOrDefaultAsync(user => user.Email == email, cancellationToken);

    public void Add(User user) => db.Users.Add(user);
}
