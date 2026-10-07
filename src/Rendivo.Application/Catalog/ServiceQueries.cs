using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Domain.Catalog;
using Rendivo.Domain.Common;

namespace Rendivo.Application.Catalog;

public sealed record GetServiceQuery(Guid ServiceId) : IQuery<ServiceResponse>;

/// <summary>The current tenant's services by name; inactive ones only when asked for.</summary>
public sealed record ListServicesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<ServiceResponse>>;

internal sealed class GetServiceQueryHandler(IServiceRepository services) : IQueryHandler<GetServiceQuery, ServiceResponse>
{
    public async Task<Result<ServiceResponse>> Handle(GetServiceQuery query, CancellationToken cancellationToken)
    {
        var service = await services.GetByIdAsync(query.ServiceId, cancellationToken);

        return service is null ? ServiceErrors.NotFound : ServiceResponse.From(service);
    }
}

internal sealed class ListServicesQueryHandler(IServiceRepository services)
    : IQueryHandler<ListServicesQuery, IReadOnlyList<ServiceResponse>>
{
    public async Task<Result<IReadOnlyList<ServiceResponse>>> Handle(ListServicesQuery query, CancellationToken cancellationToken)
    {
        var list = await services.ListAsync(query.IncludeInactive, cancellationToken);

        return Result<IReadOnlyList<ServiceResponse>>.Success([.. list.Select(ServiceResponse.From)]);
    }
}
