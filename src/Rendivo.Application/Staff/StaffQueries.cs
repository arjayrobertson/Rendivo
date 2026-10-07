using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Domain.Common;
using Rendivo.Domain.Staff;

namespace Rendivo.Application.Staff;

public sealed record GetStaffMemberQuery(Guid StaffMemberId) : IQuery<StaffMemberResponse>;

public sealed record ListStaffQuery : IQuery<IReadOnlyList<StaffMemberResponse>>;

/// <summary>The signed-in user's own staff profile in the current tenant, for staff to find their ID.</summary>
public sealed record GetMyStaffProfileQuery : IQuery<StaffMemberResponse>;

internal sealed class GetStaffMemberQueryHandler(IStaffMemberRepository staff)
    : IQueryHandler<GetStaffMemberQuery, StaffMemberResponse>
{
    public async Task<Result<StaffMemberResponse>> Handle(GetStaffMemberQuery query, CancellationToken cancellationToken)
    {
        var staffMember = await staff.GetByIdAsync(query.StaffMemberId, cancellationToken);

        return staffMember is null ? StaffErrors.NotFound : StaffMemberResponse.From(staffMember);
    }
}

internal sealed class ListStaffQueryHandler(IStaffMemberRepository staff)
    : IQueryHandler<ListStaffQuery, IReadOnlyList<StaffMemberResponse>>
{
    public async Task<Result<IReadOnlyList<StaffMemberResponse>>> Handle(ListStaffQuery query, CancellationToken cancellationToken)
    {
        var list = await staff.ListAsync(cancellationToken);

        return Result<IReadOnlyList<StaffMemberResponse>>.Success([.. list.Select(StaffMemberResponse.From)]);
    }
}

internal sealed class GetMyStaffProfileQueryHandler(ICurrentUser currentUser, IStaffMemberRepository staff)
    : IQueryHandler<GetMyStaffProfileQuery, StaffMemberResponse>
{
    public async Task<Result<StaffMemberResponse>> Handle(GetMyStaffProfileQuery query, CancellationToken cancellationToken)
    {
        var staffMember = currentUser.UserId is { } userId
            ? await staff.GetByUserIdAsync(userId, cancellationToken)
            : null;

        return staffMember is null ? StaffErrors.NotFound : StaffMemberResponse.From(staffMember);
    }
}
