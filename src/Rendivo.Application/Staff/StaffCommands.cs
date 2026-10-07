using FluentValidation;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Application.Booking;
using Rendivo.Application.Catalog;
using Rendivo.Domain.Catalog;
using Rendivo.Domain.Common;
using Rendivo.Domain.Staff;

namespace Rendivo.Application.Staff;

/// <summary>Adds a staff member, without an account (SVC-005). New staff members are active.</summary>
public sealed record CreateStaffMemberCommand(string DisplayName) : ICommand<StaffMemberResponse>;

public sealed record RenameStaffMemberCommand(Guid StaffMemberId, string DisplayName) : ICommand<StaffMemberResponse>;

/// <summary>Deactivates or reactivates a staff member. Staff members are never deleted.</summary>
public sealed record SetStaffMemberActiveCommand(Guid StaffMemberId, bool IsActive) : ICommand<StaffMemberResponse>;

/// <summary>Replaces the services a staff member offers (SVC-006). Each must be one of the tenant's services.</summary>
public sealed record AssignStaffServicesCommand(Guid StaffMemberId, IReadOnlyList<Guid> ServiceIds) : ICommand<StaffMemberResponse>;

internal static class StaffValidation
{
    public const int MaxServicesPerStaffMember = 200;

    public static void ValidDisplayName<T>(this IRuleBuilder<T, string> rule) => rule
        .NotEmpty().WithMessage("Enter the staff member's name.")
        .Must(name => name.Trim().Length <= StaffMember.DisplayNameMaxLength)
        .WithMessage($"Use at most {StaffMember.DisplayNameMaxLength} characters.");
}

internal sealed class CreateStaffMemberCommandValidator : AbstractValidator<CreateStaffMemberCommand>
{
    public CreateStaffMemberCommandValidator() => RuleFor(command => command.DisplayName).ValidDisplayName();
}

internal sealed class RenameStaffMemberCommandValidator : AbstractValidator<RenameStaffMemberCommand>
{
    public RenameStaffMemberCommandValidator() => RuleFor(command => command.DisplayName).ValidDisplayName();
}

internal sealed class AssignStaffServicesCommandValidator : AbstractValidator<AssignStaffServicesCommand>
{
    public AssignStaffServicesCommandValidator() => RuleFor(command => command.ServiceIds)
        .NotNull().WithMessage("List the services this staff member offers. Use an empty list for none.")
        .Must(ids => ids.Count <= StaffValidation.MaxServicesPerStaffMember)
        .WithMessage($"Use at most {StaffValidation.MaxServicesPerStaffMember} services.");
}

internal sealed class CreateStaffMemberCommandHandler(
    ITenantContext tenantContext,
    IStaffMemberRepository staff,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<CreateStaffMemberCommand, StaffMemberResponse>
{
    public async Task<Result<StaffMemberResponse>> Handle(CreateStaffMemberCommand command, CancellationToken cancellationToken)
    {
        var staffMember = StaffMember.Create(
            tenantContext.RequiredTenantId(), command.DisplayName, timeProvider.GetUtcNow().UtcDateTime);
        staff.Add(staffMember);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return StaffMemberResponse.From(staffMember);
    }
}

internal sealed class RenameStaffMemberCommandHandler(IStaffMemberRepository staff, IUnitOfWork unitOfWork)
    : ICommandHandler<RenameStaffMemberCommand, StaffMemberResponse>
{
    public async Task<Result<StaffMemberResponse>> Handle(RenameStaffMemberCommand command, CancellationToken cancellationToken)
    {
        var staffMember = await staff.GetByIdAsync(command.StaffMemberId, cancellationToken);
        if (staffMember is null)
        {
            return StaffErrors.NotFound;
        }

        staffMember.Rename(command.DisplayName);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return StaffMemberResponse.From(staffMember);
    }
}

internal sealed class SetStaffMemberActiveCommandHandler(
    IStaffMemberRepository staff,
    IAppointmentRepository appointments,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<SetStaffMemberActiveCommand, StaffMemberResponse>
{
    public async Task<Result<StaffMemberResponse>> Handle(SetStaffMemberActiveCommand command, CancellationToken cancellationToken)
    {
        var staffMember = await staff.GetByIdAsync(command.StaffMemberId, cancellationToken);
        if (staffMember is null)
        {
            return StaffErrors.NotFound;
        }

        if (command.IsActive)
        {
            staffMember.Activate();
        }
        else if (await appointments.AnyActiveUpcomingAsync(staffMember.Id, null, timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
        {
            return StaffErrors.HasUpcomingAppointments;
        }
        else
        {
            staffMember.Deactivate();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return StaffMemberResponse.From(staffMember);
    }
}

internal sealed class AssignStaffServicesCommandHandler(
    IStaffMemberRepository staff,
    IServiceRepository services,
    IUnitOfWork unitOfWork) : ICommandHandler<AssignStaffServicesCommand, StaffMemberResponse>
{
    public async Task<Result<StaffMemberResponse>> Handle(AssignStaffServicesCommand command, CancellationToken cancellationToken)
    {
        var staffMember = await staff.GetByIdAsync(command.StaffMemberId, cancellationToken);
        if (staffMember is null)
        {
            return StaffErrors.NotFound;
        }

        // Another tenant's service IDs aren't found either: the lookup only sees the current tenant (TEN-005).
        var wanted = command.ServiceIds.ToHashSet();
        var existing = await services.FindExistingIdsAsync(wanted, cancellationToken);
        if (existing.Count != wanted.Count)
        {
            return ServiceErrors.NotFound;
        }

        staffMember.AssignServices(wanted);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return StaffMemberResponse.From(staffMember);
    }
}
