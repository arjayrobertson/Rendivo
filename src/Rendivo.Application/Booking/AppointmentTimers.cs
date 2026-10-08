using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Notifications;
using Rendivo.Domain.Booking;

namespace Rendivo.Application.Booking;

/// <summary>The current tenant's appointment reminders.</summary>
public interface IAppointmentReminderRepository
{
    /// <summary>Whether a reminder was sent for the appointment starting at <paramref name="startUtc"/>.</summary>
    Task<bool> ExistsAsync(Guid appointmentId, DateTime startUtc, CancellationToken cancellationToken);

    void Add(AppointmentReminder reminder);
}

/// <summary>
/// Reminds customers of confirmed appointments a day before they start (NTF-002): schedules a reminder whenever an
/// appointment is confirmed at a new time, and sends it when it comes due if it's still up to date.
/// </summary>
internal sealed class AppointmentReminders(
    IEventScheduler scheduler,
    IAppointmentRepository appointments,
    ICustomerRepository customers,
    IAppointmentReminderRepository reminders,
    BookingTargets targets,
    INotificationOutbox notifications,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : IDomainEventHandler<AppointmentBooked>,
        IDomainEventHandler<AppointmentConfirmed>,
        IDomainEventHandler<AppointmentRescheduled>,
        IDomainEventHandler<AppointmentReminderDue>
{
    public Task HandleAsync(AppointmentBooked domainEvent, EventActor actor, CancellationToken cancellationToken) =>
        ScheduleAsync(domainEvent, cancellationToken);

    public Task HandleAsync(AppointmentConfirmed domainEvent, EventActor actor, CancellationToken cancellationToken) =>
        ScheduleAsync(domainEvent, cancellationToken);

    public Task HandleAsync(AppointmentRescheduled domainEvent, EventActor actor, CancellationToken cancellationToken) =>
        ScheduleAsync(domainEvent, cancellationToken);

    public async Task HandleAsync(AppointmentReminderDue domainEvent, EventActor actor, CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var appointment = await appointments.GetByIdAsync(domainEvent.AppointmentId, cancellationToken);

        // Cancelled, moved (the move scheduled its own reminder), started, or already reminded: nothing to send.
        if (appointment is not { Status: AppointmentStatus.Confirmed }
            || appointment.StartUtc != domainEvent.StartUtc
            || nowUtc >= appointment.StartUtc
            || await reminders.ExistsAsync(appointment.Id, appointment.StartUtc, cancellationToken))
        {
            return;
        }

        var customer = await customers.GetByIdAsync(appointment.CustomerId, cancellationToken);
        var target = await targets.OfAsync(appointment, cancellationToken);
        if (customer is null || target is null)
        {
            return;
        }

        reminders.Add(AppointmentReminder.For(appointment, nowUtc));
        notifications.Add(new AppointmentReminderNotification(
            customer.Email.Value, customer.Name, target.Business, target.Details(appointment), HasManageLink: appointment.ManageTokenHash is not null));
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintException)
        {
            // Another sender sent this reminder meanwhile; this one's email wasn't saved.
        }
    }

    private async Task ScheduleAsync(AppointmentEvent change, CancellationToken cancellationToken)
    {
        var dueAtUtc = change.StartUtc - AppointmentReminder.LeadTime;

        // Pending until confirmed; and a customer who books, or is moved, less than a day ahead needs no reminder.
        if (change.Status != AppointmentStatus.Confirmed || dueAtUtc <= change.OccurredAtUtc)
        {
            return;
        }

        scheduler.Schedule(
            new AppointmentReminderDue(change.AppointmentId, change.TenantId, change.StartUtc, dueAtUtc), dueAtUtc, expiresAtUtc: change.StartUtc);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// Expires pending bookings that aren't confirmed in time (STS-006): schedules the expiry when one is booked, and when it
/// comes due, expires the booking unless it was confirmed or cancelled meanwhile.
/// </summary>
internal sealed class PendingAppointmentExpiry(
    IEventScheduler scheduler,
    IAppointmentRepository appointments,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : IDomainEventHandler<AppointmentBooked>,
        IDomainEventHandler<PendingAppointmentExpiryDue>
{
    /// <summary>How long an expiry is retried, at most, if it can't be done when due.</summary>
    public static readonly TimeSpan RetryLimit = TimeSpan.FromDays(7);

    public async Task HandleAsync(AppointmentBooked domainEvent, EventActor actor, CancellationToken cancellationToken)
    {
        if (domainEvent.Status != AppointmentStatus.Pending
            || await appointments.GetByIdAsync(domainEvent.AppointmentId, cancellationToken) is not { Status: AppointmentStatus.Pending } appointment
            || appointment.PendingExpiresAtUtc is not { } expiresAtUtc)
        {
            return;
        }

        scheduler.Schedule(
            new PendingAppointmentExpiryDue(appointment.Id, appointment.TenantId, expiresAtUtc), expiresAtUtc, expiresAtUtc + RetryLimit);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task HandleAsync(PendingAppointmentExpiryDue domainEvent, EventActor actor, CancellationToken cancellationToken)
    {
        var appointment = await appointments.GetByIdAsync(domainEvent.AppointmentId, cancellationToken);
        if (appointment is not { Status: AppointmentStatus.Pending })
        {
            return;
        }

        // Fails if it isn't due yet, or if the booking changed meanwhile; the event is retried, and then finds it as it is.
        if (appointment.Expire(timeProvider.GetUtcNow().UtcDateTime).IsFailure)
        {
            throw new InvalidOperationException($"Appointment {appointment.Id} isn't past its expiry yet.");
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
