using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Staff;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Common;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Booking;

/// <summary>The changes to one of the current tenant's appointments, oldest first (F-027). Owners, or the appointment's staff member.</summary>
public sealed record GetAppointmentHistoryQuery(Guid AppointmentId) : IQuery<IReadOnlyList<AppointmentHistoryEntryResponse>>;

/// <param name="Status">The appointment's status after the change.</param>
/// <param name="PreviousStartUtc">For a reschedule, where it moved from.</param>
/// <param name="IsLate">A cancellation or reschedule inside the cancellation deadline.</param>
/// <param name="ByUserId">Who made the change, or null without signing in, such as a guest with a code or link.</param>
/// <param name="ByRole">Their role at the business.</param>
public sealed record AppointmentHistoryEntryResponse(
    AppointmentHistoryKind Kind,
    AppointmentStatus Status,
    Guid StaffMemberId,
    DateTime StartUtc,
    Guid? PreviousStaffMemberId,
    DateTime? PreviousStartUtc,
    bool IsLate,
    Guid? ByUserId,
    TenantRole? ByRole,
    DateTime OccurredAtUtc)
{
    internal static AppointmentHistoryEntryResponse From(AppointmentHistoryEntry entry) => new(
        entry.Kind,
        entry.Status,
        entry.StaffMemberId,
        entry.StartUtc,
        entry.PreviousStaffMemberId,
        entry.PreviousStartUtc,
        entry.IsLate,
        entry.ByUserId,
        entry.ByRole,
        entry.OccurredAtUtc);
}

/// <summary>The current tenant's appointment histories.</summary>
public interface IAppointmentHistoryRepository
{
    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>An appointment's entries, oldest first.</summary>
    Task<IReadOnlyList<AppointmentHistoryEntry>> ListAsync(Guid appointmentId, CancellationToken cancellationToken);

    void Add(AppointmentHistoryEntry entry);
}

internal sealed class GetAppointmentHistoryQueryHandler(
    ICurrentUser currentUser,
    IStaffMemberRepository staff,
    IAppointmentRepository appointments,
    IAppointmentHistoryRepository history) : IQueryHandler<GetAppointmentHistoryQuery, IReadOnlyList<AppointmentHistoryEntryResponse>>
{
    public async Task<Result<IReadOnlyList<AppointmentHistoryEntryResponse>>> Handle(
        GetAppointmentHistoryQuery query,
        CancellationToken cancellationToken)
    {
        var appointment = await appointments.GetByIdAsync(query.AppointmentId, cancellationToken);
        if (appointment is null || !await AppointmentAccess.CanSeeAsync(currentUser, staff, appointment, cancellationToken))
        {
            return AppointmentErrors.NotFound;
        }

        var entries = await history.ListAsync(appointment.Id, cancellationToken);
        return Result<IReadOnlyList<AppointmentHistoryEntryResponse>>.Success([.. entries.Select(AppointmentHistoryEntryResponse.From)]);
    }
}

/// <summary>
/// Records every change to an appointment in its history (HIS-001), once per event even when it's delivered again
/// (HIS-002).
/// </summary>
internal sealed class AppointmentHistoryRecorder(IAppointmentHistoryRepository history, IUnitOfWork unitOfWork)
    : IDomainEventHandler<AppointmentBooked>,
        IDomainEventHandler<AppointmentConfirmed>,
        IDomainEventHandler<AppointmentRescheduled>,
        IDomainEventHandler<AppointmentCancelled>,
        IDomainEventHandler<AppointmentCompleted>,
        IDomainEventHandler<AppointmentMarkedNoShow>,
        IDomainEventHandler<AppointmentExpired>
{
    public Task HandleAsync(AppointmentBooked domainEvent, EventActor actor, CancellationToken cancellationToken) =>
        RecordAsync(domainEvent, actor, cancellationToken);

    public Task HandleAsync(AppointmentConfirmed domainEvent, EventActor actor, CancellationToken cancellationToken) =>
        RecordAsync(domainEvent, actor, cancellationToken);

    public Task HandleAsync(AppointmentRescheduled domainEvent, EventActor actor, CancellationToken cancellationToken) =>
        RecordAsync(domainEvent, actor, cancellationToken);

    public Task HandleAsync(AppointmentCancelled domainEvent, EventActor actor, CancellationToken cancellationToken) =>
        RecordAsync(domainEvent, actor, cancellationToken);

    public Task HandleAsync(AppointmentCompleted domainEvent, EventActor actor, CancellationToken cancellationToken) =>
        RecordAsync(domainEvent, actor, cancellationToken);

    public Task HandleAsync(AppointmentMarkedNoShow domainEvent, EventActor actor, CancellationToken cancellationToken) =>
        RecordAsync(domainEvent, actor, cancellationToken);

    public Task HandleAsync(AppointmentExpired domainEvent, EventActor actor, CancellationToken cancellationToken) =>
        RecordAsync(domainEvent, actor, cancellationToken);

    private async Task RecordAsync(AppointmentEvent change, EventActor actor, CancellationToken cancellationToken)
    {
        if (await history.ExistsAsync(change.Id, cancellationToken))
        {
            return;
        }

        history.Add(AppointmentHistoryEntry.For(change, actor.UserId, actor.Role));
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintException)
        {
            // Another sender recorded the same event meanwhile.
        }
    }
}
