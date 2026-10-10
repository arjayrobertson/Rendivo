using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Catalog;
using Rendivo.Application.Staff;
using Rendivo.Domain.Common;

namespace Rendivo.Application.Scheduling;

/// <summary>The current tenant's active services, by name, for its booking pages (F-047).</summary>
public sealed record ListPublicServicesQuery : IQuery<IReadOnlyList<PublicServiceResponse>>;

/// <summary>
/// The current tenant's active staff members, by name, for its booking pages (F-047). Only those who offer
/// <paramref name="ServiceId"/> when it's given.
/// </summary>
public sealed record ListPublicStaffQuery(Guid? ServiceId) : IQuery<IReadOnlyList<PublicStaffMemberResponse>>;

/// <summary>What customers see of a service. The buffer is the business's own concern.</summary>
public sealed record PublicServiceResponse(Guid Id, string Name, int DurationMinutes, decimal Price, decimal Deposit);

/// <summary>What customers see of a staff member.</summary>
public sealed record PublicStaffMemberResponse(Guid Id, string DisplayName);

internal sealed class ListPublicServicesQueryHandler(IServiceRepository services)
    : IQueryHandler<ListPublicServicesQuery, IReadOnlyList<PublicServiceResponse>>
{
    public async Task<Result<IReadOnlyList<PublicServiceResponse>>> Handle(ListPublicServicesQuery query, CancellationToken cancellationToken)
    {
        var active = await services.ListAsync(includeInactive: false, cancellationToken);

        return Result<IReadOnlyList<PublicServiceResponse>>.Success(
            [.. active.Select(service => new PublicServiceResponse(service.Id, service.Name, (int)service.Duration.TotalMinutes, service.Price, service.Deposit))]);
    }
}

internal sealed class ListPublicStaffQueryHandler(IStaffMemberRepository staff)
    : IQueryHandler<ListPublicStaffQuery, IReadOnlyList<PublicStaffMemberResponse>>
{
    public async Task<Result<IReadOnlyList<PublicStaffMemberResponse>>> Handle(ListPublicStaffQuery query, CancellationToken cancellationToken)
    {
        var active = await staff.ListActiveAsync(query.ServiceId, cancellationToken);

        return Result<IReadOnlyList<PublicStaffMemberResponse>>.Success(
            [.. active.Select(staffMember => new PublicStaffMemberResponse(staffMember.Id, staffMember.DisplayName))]);
    }
}
