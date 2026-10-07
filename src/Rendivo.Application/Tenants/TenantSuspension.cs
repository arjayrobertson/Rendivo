using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Domain.Common;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Tenants;

/// <summary>Suspends a tenant: its public endpoints and new bookings stop, and its data is kept (F-002, TEN-004).</summary>
public sealed record SuspendTenantCommand(string Slug) : ICommand<TenantStatusResponse>;

/// <summary>Makes a suspended tenant active again (F-002).</summary>
public sealed record ReactivateTenantCommand(string Slug) : ICommand<TenantStatusResponse>;

public sealed record TenantStatusResponse(Guid TenantId, string Slug, TenantStatus Status, DateTime? SuspendedAtUtc)
{
    internal static TenantStatusResponse From(Tenant tenant) =>
        new(tenant.Id, tenant.Slug.Value, tenant.Status, tenant.SuspendedAtUtc);
}

internal sealed class SuspendTenantCommandHandler(ITenantRepository tenants, IUnitOfWork unitOfWork, TimeProvider timeProvider)
    : ICommandHandler<SuspendTenantCommand, TenantStatusResponse>
{
    public async Task<Result<TenantStatusResponse>> Handle(SuspendTenantCommand command, CancellationToken cancellationToken)
    {
        var tenant = Slug.TryCreate(command.Slug, out var slug) ? await tenants.GetBySlugAsync(slug, cancellationToken) : null;
        if (tenant is null)
        {
            return TenantErrors.NotFound;
        }

        tenant.Suspend(timeProvider.GetUtcNow().UtcDateTime);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return TenantStatusResponse.From(tenant);
    }
}

internal sealed class ReactivateTenantCommandHandler(ITenantRepository tenants, IUnitOfWork unitOfWork)
    : ICommandHandler<ReactivateTenantCommand, TenantStatusResponse>
{
    public async Task<Result<TenantStatusResponse>> Handle(ReactivateTenantCommand command, CancellationToken cancellationToken)
    {
        var tenant = Slug.TryCreate(command.Slug, out var slug) ? await tenants.GetBySlugAsync(slug, cancellationToken) : null;
        if (tenant is null)
        {
            return TenantErrors.NotFound;
        }

        tenant.Reactivate();
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return TenantStatusResponse.From(tenant);
    }
}
