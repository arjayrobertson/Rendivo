using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Tenants;
using Rendivo.Application.Users;
using Rendivo.Domain.Tenants;
using Rendivo.Domain.Users;

namespace Rendivo.Application.UnitTests.Fakes;

/// <summary>
/// The repositories and unit of work over in-memory lists. Like a database, added records are only visible after
/// <see cref="IUnitOfWork.SaveChangesAsync"/>.
/// </summary>
internal sealed class FakeDatabase : ITenantRepository, IUserRepository, ITenantMembershipRepository, IUnitOfWork
{
    private readonly List<object> _added = [];

    public List<Tenant> Tenants { get; } = [];

    public List<User> Users { get; } = [];

    public List<TenantMembership> Memberships { get; } = [];

    public int SaveCount { get; private set; }

    /// <summary>Runs at the start of the next save, for example to simulate another request saving first.</summary>
    public Action? BeforeNextSave { get; set; }

    public User SeedUser(string email, string password, DateTime createdAtUtc = default)
    {
        var user = User.Create(EmailAddress.Create(email), FakePasswordHasher.HashOf(password), createdAtUtc);
        Users.Add(user);
        return user;
    }

    public Tenant SeedTenant(string slug, DateTime createdAtUtc = default)
    {
        var tenant = Tenant.Register($"Business {slug}", Slug.Create(slug), TimeZones.Default, createdAtUtc);
        Tenants.Add(tenant);
        return tenant;
    }

    public TenantMembership SeedMembership(Tenant tenant, User user, TenantRole role, DateTime createdAtUtc)
    {
        var membership = TenantMembership.Create(tenant.Id, user.Id, role, createdAtUtc);
        Memberships.Add(membership);
        return membership;
    }

    Task<Tenant?> ITenantRepository.GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Tenants.SingleOrDefault(tenant => tenant.Id == id));

    public Task<Tenant?> GetBySlugAsync(Slug slug, CancellationToken cancellationToken) =>
        Task.FromResult(Tenants.SingleOrDefault(tenant => tenant.Slug == slug));

    public Task<bool> SlugExistsAsync(Slug slug, CancellationToken cancellationToken) =>
        Task.FromResult(Tenants.Any(tenant => tenant.Slug == slug));

    public void Add(Tenant tenant) => _added.Add(tenant);

    Task<User?> IUserRepository.GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Users.SingleOrDefault(user => user.Id == id));

    public Task<User?> GetByEmailAsync(EmailAddress email, CancellationToken cancellationToken) =>
        Task.FromResult(Users.SingleOrDefault(user => user.Email == email));

    public void Add(User user) => _added.Add(user);

    public void Add(TenantMembership membership) => _added.Add(membership);

    /// <summary>The tenant that tenant-filtered lookups see, like the database's tenant query filter.</summary>
    public Guid? CurrentTenantId { get; set; }

    public Task<TenantMembership?> GetInCurrentTenantAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(Memberships.SingleOrDefault(membership => membership.UserId == userId && membership.TenantId == CurrentTenantId));

    public Task<IReadOnlyList<MembershipSummary>> ListForUserAcrossTenantsAsync(Guid userId, CancellationToken cancellationToken)
    {
        IReadOnlyList<MembershipSummary> memberships =
        [
            .. from membership in Memberships
               join tenant in Tenants on membership.TenantId equals tenant.Id
               where membership.UserId == userId
               orderby membership.CreatedAtUtc
               select new MembershipSummary(tenant.Id, tenant.Slug.Value, tenant.Name, membership.Role),
        ];

        return Task.FromResult(memberships);
    }

    public Task<Domain.Common.Result<T>> InTransactionAsync<T>(
        Func<CancellationToken, Task<Domain.Common.Result<T>>> work,
        CancellationToken cancellationToken) => work(cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        var beforeSave = BeforeNextSave;
        BeforeNextSave = null;
        beforeSave?.Invoke();

        Tenants.AddRange(_added.OfType<Tenant>());
        Users.AddRange(_added.OfType<User>());
        Memberships.AddRange(_added.OfType<TenantMembership>());
        _added.Clear();
        SaveCount++;

        return Task.CompletedTask;
    }
}
