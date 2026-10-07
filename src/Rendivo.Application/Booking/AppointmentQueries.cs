using FluentValidation;
using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Auth;
using Rendivo.Application.Staff;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Common;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Booking;

/// <summary>An appointment, for an owner or its own staff member.</summary>
public sealed record GetAppointmentQuery(Guid AppointmentId) : IQuery<AppointmentResponse>;

/// <summary>
/// Appointments that overlap <c>[FromUtc, ToUtc)</c>, earliest first, in every status. Owners see all, or one
/// staff member's (F-024); staff see their own (F-031). The period defaults to the next 7 days and spans at most 92.
/// </summary>
public sealed record ListAppointmentsQuery(DateTime? FromUtc, DateTime? ToUtc, Guid? StaffMemberId)
    : IQuery<IReadOnlyList<AppointmentResponse>>;

internal sealed class ListAppointmentsQueryValidator : AbstractValidator<ListAppointmentsQuery>
{
    public static readonly TimeSpan DefaultSpan = TimeSpan.FromDays(7);
    public static readonly TimeSpan MaxSpan = TimeSpan.FromDays(92);

    public ListAppointmentsQueryValidator()
    {
        RuleFor(query => query.FromUtc)
            .Must(from => from!.Value.Kind == DateTimeKind.Utc).WithMessage("Use a UTC time ending in Z.")
            .When(query => query.FromUtc is not null);
        RuleFor(query => query.ToUtc)
            .Must(to => to!.Value.Kind == DateTimeKind.Utc).WithMessage("Use a UTC time ending in Z.")
            .When(query => query.ToUtc is not null);
        RuleFor(query => query.ToUtc)
            .Must((query, to) => to > query.FromUtc && to - query.FromUtc <= MaxSpan)
            .WithMessage($"End the period after it starts, at most {MaxSpan.TotalDays} days later.")
            .When(query => query.FromUtc is not null && query.ToUtc is not null);
    }
}

internal sealed class GetAppointmentQueryHandler(
    ICurrentUser currentUser,
    IStaffMemberRepository staff,
    ICustomerRepository customers,
    IAppointmentRepository appointments) : IQueryHandler<GetAppointmentQuery, AppointmentResponse>
{
    public async Task<Result<AppointmentResponse>> Handle(GetAppointmentQuery query, CancellationToken cancellationToken)
    {
        var appointment = await appointments.GetByIdAsync(query.AppointmentId, cancellationToken);
        if (appointment is null || !await AppointmentAccess.CanSeeAsync(currentUser, staff, appointment, cancellationToken))
        {
            return AppointmentErrors.NotFound;
        }

        return await AppointmentResults.WithCustomerAsync(appointment, customers, cancellationToken);
    }
}

internal sealed class ListAppointmentsQueryHandler(
    ICurrentUser currentUser,
    IStaffMemberRepository staff,
    ICustomerRepository customers,
    IAppointmentRepository appointments,
    TimeProvider timeProvider) : IQueryHandler<ListAppointmentsQuery, IReadOnlyList<AppointmentResponse>>
{
    public async Task<Result<IReadOnlyList<AppointmentResponse>>> Handle(ListAppointmentsQuery query, CancellationToken cancellationToken)
    {
        var staffMemberId = query.StaffMemberId;
        if (currentUser.Role != TenantRole.Owner)
        {
            var own = currentUser.UserId is { } userId ? await staff.GetByUserIdAsync(userId, cancellationToken) : null;
            if (own is null)
            {
                return StaffErrors.NotFound;
            }

            if (staffMemberId is not null && staffMemberId != own.Id)
            {
                return AuthErrors.Forbidden;
            }

            staffMemberId = own.Id;
        }

        var fromUtc = query.FromUtc ?? timeProvider.GetUtcNow().UtcDateTime;
        var toUtc = query.ToUtc ?? fromUtc + ListAppointmentsQueryValidator.DefaultSpan;
        var list = await appointments.ListAsync(fromUtc, toUtc, staffMemberId, cancellationToken);

        return Result<IReadOnlyList<AppointmentResponse>>.Success(
            await AppointmentResults.WithCustomersAsync(list, customers, cancellationToken));
    }
}
