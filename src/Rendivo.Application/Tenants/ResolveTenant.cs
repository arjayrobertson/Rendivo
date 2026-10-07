using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Domain.Common;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Tenants;

/// <summary>
/// Finds the tenant a public URL names by its slug (AUTH-004). Fails with <c>Tenant.NotFound</c> for an unknown
/// slug (TEN-006) and <c>Tenant.Suspended</c> for a suspended tenant (TEN-004).
/// </summary>
public sealed record ResolveTenantQuery(string Slug) : IQuery<Guid>;

internal sealed class ResolveTenantQueryHandler(ITenantRepository tenants) : IQueryHandler<ResolveTenantQuery, Guid>
{
    public async Task<Result<Guid>> Handle(ResolveTenantQuery query, CancellationToken cancellationToken)
    {
        var tenant = Slug.TryCreate(query.Slug, out var slug)
            ? await tenants.GetBySlugAsync(slug, cancellationToken)
            : null;

        if (tenant is null)
        {
            return TenantErrors.NotFound;
        }

        if (tenant.IsSuspended)
        {
            return TenantErrors.Suspended;
        }

        return tenant.Id;
    }
}
