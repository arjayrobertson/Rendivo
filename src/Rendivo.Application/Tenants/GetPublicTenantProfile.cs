using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Domain.Common;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Tenants;

/// <summary>The current tenant's public details, for its booking pages (F-003).</summary>
public sealed record GetPublicTenantProfileQuery : IQuery<PublicTenantProfileResponse>;

public sealed record PublicTenantProfileResponse(string Name, string Slug, string TimeZoneId);

internal sealed class GetPublicTenantProfileQueryHandler(ITenantContext tenantContext, ITenantRepository tenants)
    : IQueryHandler<GetPublicTenantProfileQuery, PublicTenantProfileResponse>
{
    public async Task<Result<PublicTenantProfileResponse>> Handle(GetPublicTenantProfileQuery query, CancellationToken cancellationToken)
    {
        var tenant = await tenants.GetByIdAsync(tenantContext.RequiredTenantId(), cancellationToken);
        if (tenant is null)
        {
            return TenantErrors.NotFound;
        }

        return new PublicTenantProfileResponse(tenant.Name, tenant.Slug.Value, tenant.TimeZoneId);
    }
}
