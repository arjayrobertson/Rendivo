using FluentValidation;
using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Auth;
using Rendivo.Domain.Common;
using Rendivo.Domain.Staff;

namespace Rendivo.Application.Staff;

/// <summary>A staff member's weekly hours. Owners and the staff member themselves can read them.</summary>
public sealed record GetWorkingHoursQuery(Guid StaffMemberId) : IQuery<WorkingHoursResponse>;

/// <summary>
/// Replaces a staff member's weekly hours (F-023). Days without ranges are days off. Only owners set working
/// hours (Q-07).
/// </summary>
public sealed record SetWorkingHoursCommand(Guid StaffMemberId, IReadOnlyList<WorkingHoursRangeInput> Ranges)
    : ICommand<WorkingHoursResponse>;

/// <param name="Start">Local time as 24-hour <c>HH:mm</c>, such as <c>09:00</c>.</param>
/// <param name="End">Local time as 24-hour <c>HH:mm</c>, later than <paramref name="Start"/> on the same day.</param>
public sealed record WorkingHoursRangeInput(DayOfWeek? DayOfWeek, string Start, string End);

internal sealed class SetWorkingHoursCommandValidator : AbstractValidator<SetWorkingHoursCommand>
{
    public const int MaxRanges = 70;

    public SetWorkingHoursCommandValidator()
    {
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(command => command.Ranges)
            .NotNull().WithMessage("List the working hours. Use an empty list for none.")
            .Must(ranges => ranges.Count <= MaxRanges).WithMessage($"Use at most {MaxRanges} ranges.");

        // Continue past a failing range, so every range's problems are reported; each range stops at its first.
        RuleForEach(command => command.Ranges).Cascade(CascadeMode.Continue).ChildRules(range =>
        {
            range.RuleLevelCascadeMode = CascadeMode.Stop;
            range.RuleFor(input => input.DayOfWeek)
                .NotNull().WithMessage("Choose the day of the week.")
                .IsInEnum().WithMessage("Use a day of the week, such as Monday.");
            range.RuleFor(input => input.Start)
                .Must(start => WorkingHoursTime.TryParse(start, out _))
                .WithMessage("Use a 24-hour time such as 09:00.");
            range.RuleFor(input => input.End)
                .Must(end => WorkingHoursTime.TryParse(end, out _))
                .WithMessage("Use a 24-hour time such as 17:00.")
                .Must((input, end) => !WorkingHoursTime.TryParse(input.Start, out var start)
                    || (WorkingHoursTime.TryParse(end, out var parsedEnd) && parsedEnd > start))
                .WithMessage("End the range after it starts, on the same day.");
        }).When(command => command.Ranges is not null);

        // Checked once every range is valid on its own (SCH-002).
        RuleFor(command => command.Ranges)
            .Must(ranges => !ToRanges(ranges).Zip(ToRanges(ranges).Skip(1)).Any(pair => pair.First.Overlaps(pair.Second)))
            .WithMessage("Ranges on the same day must not overlap.")
            .When(command => command.Ranges is not null && command.Ranges.All(IsValid));
    }

    internal static IEnumerable<WorkingHoursRange> ToRanges(IEnumerable<WorkingHoursRangeInput> inputs) =>
        inputs
            .Select(input =>
            {
                WorkingHoursTime.TryParse(input.Start, out var start);
                WorkingHoursTime.TryParse(input.End, out var end);
                return new WorkingHoursRange(input.DayOfWeek!.Value, start, end);
            })
            .OrderBy(range => range.Day)
            .ThenBy(range => range.Start);

    private static bool IsValid(WorkingHoursRangeInput input) =>
        input.DayOfWeek is { } day
        && Enum.IsDefined(day)
        && WorkingHoursTime.TryParse(input.Start, out var start)
        && WorkingHoursTime.TryParse(input.End, out var end)
        && end > start;
}

internal sealed class GetWorkingHoursQueryHandler(ICurrentUser currentUser, IStaffMemberRepository staff)
    : IQueryHandler<GetWorkingHoursQuery, WorkingHoursResponse>
{
    public async Task<Result<WorkingHoursResponse>> Handle(GetWorkingHoursQuery query, CancellationToken cancellationToken)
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

        return WorkingHoursResponse.From(staffMember);
    }
}

internal sealed class SetWorkingHoursCommandHandler(IStaffMemberRepository staff, IUnitOfWork unitOfWork)
    : ICommandHandler<SetWorkingHoursCommand, WorkingHoursResponse>
{
    public async Task<Result<WorkingHoursResponse>> Handle(SetWorkingHoursCommand command, CancellationToken cancellationToken)
    {
        var staffMember = await staff.GetByIdAsync(command.StaffMemberId, cancellationToken);
        if (staffMember is null)
        {
            return StaffErrors.NotFound;
        }

        staffMember.SetWorkingHours(SetWorkingHoursCommandValidator.ToRanges(command.Ranges));
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return WorkingHoursResponse.From(staffMember);
    }
}
