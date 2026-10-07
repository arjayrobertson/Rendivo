using FluentValidation;
using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Application.Auth;
using Rendivo.Application.Booking;
using Rendivo.Domain.Common;
using Rendivo.Domain.Staff;

namespace Rendivo.Application.Staff;

/// <summary>
/// Adds time off for a staff member (F-030). Staff add their own; owners add anyone's (AUTH-005). It may span
/// several days (SCH-004).
/// </summary>
/// <param name="StartUtc">The first unavailable instant, in UTC.</param>
/// <param name="EndUtc">The instant the staff member is available again, in UTC.</param>
public sealed record AddTimeOffCommand(Guid StaffMemberId, DateTime? StartUtc, DateTime? EndUtc, string? Reason)
    : ICommand<AddedTimeOffResponse>;

/// <summary>
/// The added time off, and the active appointments inside it. They aren't cancelled; they're listed so they can be
/// rescheduled or cancelled (SCH-005).
/// </summary>
public sealed record AddedTimeOffResponse(TimeOffResponse TimeOff, IReadOnlyList<AppointmentSummaryResponse> OverlappingAppointments);

/// <summary>A staff member's time off that hasn't ended by <paramref name="FromUtc"/> (now when null), earliest first.</summary>
public sealed record ListTimeOffQuery(Guid StaffMemberId, DateTime? FromUtc) : IQuery<IReadOnlyList<TimeOffResponse>>;

/// <summary>Removes time off. Staff remove their own; owners remove anyone's (AUTH-005).</summary>
public sealed record RemoveTimeOffCommand(Guid StaffMemberId, Guid TimeOffId) : ICommand<TimeOffResponse>;

internal sealed class AddTimeOffCommandValidator : AbstractValidator<AddTimeOffCommand>
{
    private const string UtcExample = "Use a UTC time ending in Z, such as 2026-12-24T01:00:00Z.";

    public AddTimeOffCommandValidator()
    {
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(command => command.StartUtc)
            .NotNull().WithMessage("Enter when the time off starts.")
            .Must(start => start!.Value.Kind == DateTimeKind.Utc).WithMessage(UtcExample);

        RuleFor(command => command.EndUtc)
            .NotNull().WithMessage("Enter when the time off ends.")
            .Must(end => end!.Value.Kind == DateTimeKind.Utc).WithMessage(UtcExample)
            .Must((command, end) => command.StartUtc is not { } start || end > start)
            .WithMessage("End the time off after it starts.");

        RuleFor(command => command.Reason)
            .MaximumLength(ScheduleException.ReasonMaxLength)
            .WithMessage($"Use at most {ScheduleException.ReasonMaxLength} characters.");
    }
}

internal sealed class ListTimeOffQueryValidator : AbstractValidator<ListTimeOffQuery>
{
    public ListTimeOffQueryValidator() => RuleFor(query => query.FromUtc)
        .Must(from => from!.Value.Kind == DateTimeKind.Utc)
        .WithMessage("Use a UTC time ending in Z.")
        .When(query => query.FromUtc is not null);
}

internal sealed class AddTimeOffCommandHandler(
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IStaffMemberRepository staff,
    IScheduleExceptionRepository timeOff,
    IAppointmentRepository appointments,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<AddTimeOffCommand, AddedTimeOffResponse>
{
    public async Task<Result<AddedTimeOffResponse>> Handle(AddTimeOffCommand command, CancellationToken cancellationToken)
    {
        var staffMember = await staff.GetByIdAsync(command.StaffMemberId, cancellationToken);
        if (staffMember is null)
        {
            return StaffErrors.NotFound;
        }

        if (!currentUser.CanManageScheduleOf(staffMember))
        {
            return AuthErrors.Forbidden;
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var period = ScheduleException.Create(
            tenantContext.RequiredTenantId(),
            staffMember.Id,
            command.StartUtc!.Value,
            command.EndUtc!.Value,
            command.Reason,
            nowUtc);
        timeOff.Add(period);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var overlapping = await appointments.ListActiveOverlappingAsync(staffMember.Id, period.StartUtc, period.EndUtc, nowUtc, cancellationToken);
        return new AddedTimeOffResponse(TimeOffResponse.From(period), [.. overlapping.Select(AppointmentSummaryResponse.From)]);
    }
}

internal sealed class ListTimeOffQueryHandler(
    ICurrentUser currentUser,
    IStaffMemberRepository staff,
    IScheduleExceptionRepository timeOff,
    TimeProvider timeProvider) : IQueryHandler<ListTimeOffQuery, IReadOnlyList<TimeOffResponse>>
{
    public async Task<Result<IReadOnlyList<TimeOffResponse>>> Handle(ListTimeOffQuery query, CancellationToken cancellationToken)
    {
        var staffMember = await staff.GetByIdAsync(query.StaffMemberId, cancellationToken);
        if (staffMember is null)
        {
            return StaffErrors.NotFound;
        }

        if (!currentUser.CanManageScheduleOf(staffMember))
        {
            return AuthErrors.Forbidden;
        }

        var fromUtc = query.FromUtc ?? timeProvider.GetUtcNow().UtcDateTime;
        var list = await timeOff.ListForStaffMemberAsync(staffMember.Id, fromUtc, cancellationToken);

        return Result<IReadOnlyList<TimeOffResponse>>.Success([.. list.Select(TimeOffResponse.From)]);
    }
}

internal sealed class RemoveTimeOffCommandHandler(
    ICurrentUser currentUser,
    IStaffMemberRepository staff,
    IScheduleExceptionRepository timeOff,
    IUnitOfWork unitOfWork) : ICommandHandler<RemoveTimeOffCommand, TimeOffResponse>
{
    public async Task<Result<TimeOffResponse>> Handle(RemoveTimeOffCommand command, CancellationToken cancellationToken)
    {
        var staffMember = await staff.GetByIdAsync(command.StaffMemberId, cancellationToken);
        if (staffMember is null)
        {
            return StaffErrors.NotFound;
        }

        if (!currentUser.CanManageScheduleOf(staffMember))
        {
            return AuthErrors.Forbidden;
        }

        var period = await timeOff.GetByIdAsync(command.TimeOffId, cancellationToken);
        if (period is null || period.StaffMemberId != staffMember.Id)
        {
            return StaffErrors.TimeOffNotFound;
        }

        timeOff.Remove(period);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return TimeOffResponse.From(period);
    }
}
