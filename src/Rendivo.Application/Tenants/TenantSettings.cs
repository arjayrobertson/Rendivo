using FluentValidation;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Domain.Common;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Tenants;

/// <summary>
/// The current tenant's settings (F-020, docs/specification.md § 4). Lead time, cancellation deadline, and slot
/// interval are whole minutes; the booking window is whole days.
/// </summary>
public sealed record TenantSettingsResponse(
    string Name,
    string Slug,
    string TimeZoneId,
    int LeadTimeMinutes,
    int BookingWindowDays,
    int CancellationDeadlineMinutes,
    int MaxGuestBookingsPerDay,
    int SlotIntervalMinutes)
{
    internal static TenantSettingsResponse From(Tenant tenant) => new(
        tenant.Name,
        tenant.Slug.Value,
        tenant.TimeZoneId,
        (int)tenant.BookingPolicy.LeadTime.TotalMinutes,
        (int)tenant.BookingPolicy.BookingWindow.TotalDays,
        (int)tenant.BookingPolicy.CancellationDeadline.TotalMinutes,
        tenant.BookingPolicy.MaxGuestBookingsPerDay,
        (int)tenant.BookingPolicy.SlotInterval.TotalMinutes);
}

public sealed record GetTenantSettingsQuery : IQuery<TenantSettingsResponse>;

/// <summary>
/// Replaces the current tenant's settings. Every value is required, so a missing one is reported instead of
/// becoming 0. The slug can't be changed in Phase 1.
/// </summary>
public sealed record UpdateTenantSettingsCommand(
    string Name,
    string TimeZoneId,
    int? LeadTimeMinutes,
    int? BookingWindowDays,
    int? CancellationDeadlineMinutes,
    int? MaxGuestBookingsPerDay,
    int? SlotIntervalMinutes) : ICommand<TenantSettingsResponse>;

internal sealed class UpdateTenantSettingsCommandValidator : AbstractValidator<UpdateTenantSettingsCommand>
{
    private static readonly int MaxLeadTimeMinutes = (int)BookingPolicy.MaxLeadTime.TotalMinutes;
    private static readonly int MinBookingWindowDays = (int)BookingPolicy.MinBookingWindow.TotalDays;
    private static readonly int MaxBookingWindowDays = (int)BookingPolicy.MaxBookingWindow.TotalDays;
    private static readonly int MaxCancellationDeadlineMinutes = (int)BookingPolicy.MaxCancellationDeadline.TotalMinutes;
    private static readonly int MinSlotIntervalMinutes = (int)BookingPolicy.MinSlotInterval.TotalMinutes;
    private static readonly int MaxSlotIntervalMinutes = (int)BookingPolicy.MaxSlotInterval.TotalMinutes;

    public UpdateTenantSettingsCommandValidator()
    {
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(command => command.Name)
            .NotEmpty().WithMessage("Enter the business name.")
            .Must(name => name.Trim().Length <= Tenant.NameMaxLength).WithMessage(TenantValidationMessages.Name);

        RuleFor(command => command.TimeZoneId)
            .NotEmpty().WithMessage("Enter a time zone.")
            .Must(TimeZones.IsValidId).WithMessage(TenantValidationMessages.TimeZone);

        RuleFor(command => command.LeadTimeMinutes)
            .NotNull().WithMessage("Enter the lead time in minutes.")
            .InclusiveBetween(0, MaxLeadTimeMinutes)
            .WithMessage($"Use 0 to {MaxLeadTimeMinutes} minutes (30 days).");

        RuleFor(command => command.BookingWindowDays)
            .NotNull().WithMessage("Enter the booking window in days.")
            .InclusiveBetween(MinBookingWindowDays, MaxBookingWindowDays)
            .WithMessage($"Use {MinBookingWindowDays} to {MaxBookingWindowDays} days.")
            .Must((command, days) => TimeSpan.FromDays(days!.Value) > TimeSpan.FromMinutes(command.LeadTimeMinutes ?? 0))
            .WithMessage("Make the booking window longer than the lead time.");

        RuleFor(command => command.CancellationDeadlineMinutes)
            .NotNull().WithMessage("Enter the cancellation deadline in minutes.")
            .InclusiveBetween(0, MaxCancellationDeadlineMinutes)
            .WithMessage($"Use 0 to {MaxCancellationDeadlineMinutes} minutes (30 days).");

        RuleFor(command => command.MaxGuestBookingsPerDay)
            .NotNull().WithMessage("Enter the most bookings a guest can make per day.")
            .InclusiveBetween(0, BookingPolicy.MaxGuestBookingsPerDayLimit)
            .WithMessage($"Use 0 to {BookingPolicy.MaxGuestBookingsPerDayLimit}. 0 turns off guest booking.");

        RuleFor(command => command.SlotIntervalMinutes)
            .NotNull().WithMessage("Enter how often slots start, in minutes.")
            .InclusiveBetween(MinSlotIntervalMinutes, MaxSlotIntervalMinutes)
            .WithMessage($"Use {MinSlotIntervalMinutes} to {MaxSlotIntervalMinutes} minutes.");
    }
}

internal sealed class GetTenantSettingsQueryHandler(ITenantContext tenantContext, ITenantRepository tenants)
    : IQueryHandler<GetTenantSettingsQuery, TenantSettingsResponse>
{
    public async Task<Result<TenantSettingsResponse>> Handle(GetTenantSettingsQuery query, CancellationToken cancellationToken)
    {
        var tenant = await tenants.GetByIdAsync(tenantContext.RequiredTenantId(), cancellationToken);
        return tenant is null ? TenantErrors.NotFound : TenantSettingsResponse.From(tenant);
    }
}

internal sealed class UpdateTenantSettingsCommandHandler(
    ITenantContext tenantContext,
    ITenantRepository tenants,
    IUnitOfWork unitOfWork) : ICommandHandler<UpdateTenantSettingsCommand, TenantSettingsResponse>
{
    public async Task<Result<TenantSettingsResponse>> Handle(UpdateTenantSettingsCommand command, CancellationToken cancellationToken)
    {
        var tenant = await tenants.GetByIdAsync(tenantContext.RequiredTenantId(), cancellationToken);
        if (tenant is null)
        {
            return TenantErrors.NotFound;
        }

        // The validator has ensured every value is present and in range.
        tenant.UpdateSettings(
            command.Name,
            command.TimeZoneId,
            new BookingPolicy(
                TimeSpan.FromMinutes(command.LeadTimeMinutes!.Value),
                TimeSpan.FromDays(command.BookingWindowDays!.Value),
                TimeSpan.FromMinutes(command.CancellationDeadlineMinutes!.Value),
                command.MaxGuestBookingsPerDay!.Value,
                TimeSpan.FromMinutes(command.SlotIntervalMinutes!.Value)));
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return TenantSettingsResponse.From(tenant);
    }
}
