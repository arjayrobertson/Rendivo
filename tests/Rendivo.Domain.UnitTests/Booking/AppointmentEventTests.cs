using Rendivo.Domain.Booking;
using Rendivo.Domain.Catalog;
using Rendivo.Domain.Tenants;

namespace Rendivo.Domain.UnitTests.Booking;

/// <summary>Every change to an appointment raises an event its history records (HIS-001).</summary>
[Trait("Rule", "HIS-001")]
public class AppointmentEventTests
{
    private static readonly DateTime Now = new(2026, 10, 8, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Start = Now.AddDays(5);
    private static readonly TimeSpan Deadline = TimeSpan.FromHours(24);

    [Fact]
    public void Booking_raises_booked_with_the_status_it_starts_in()
    {
        var confirmed = Book();
        var pending = Appointment.BookPending(Guid.NewGuid(), Guid.NewGuid(), Cleaning(), Guid.NewGuid(), Start, Now);

        var booked = confirmed.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<AppointmentBooked>();
        booked.ShouldSatisfyAllConditions(
            e => e.AppointmentId.ShouldBe(confirmed.Id),
            e => e.TenantId.ShouldBe(confirmed.TenantId),
            e => e.Status.ShouldBe(AppointmentStatus.Confirmed),
            e => e.StaffMemberId.ShouldBe(confirmed.StaffMemberId),
            e => e.StartUtc.ShouldBe(Start),
            e => e.OccurredAtUtc.ShouldBe(Now));
        pending.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<AppointmentBooked>().Status.ShouldBe(AppointmentStatus.Pending);
    }

    [Fact]
    public void Confirming_raises_confirmed()
    {
        var appointment = Appointment.BookPending(Guid.NewGuid(), Guid.NewGuid(), Cleaning(), Guid.NewGuid(), Start, Now);
        appointment.ClearDomainEvents();

        appointment.Confirm(Now.AddMinutes(5));

        appointment.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<AppointmentConfirmed>().Status.ShouldBe(AppointmentStatus.Confirmed);
    }

    [Fact]
    public void Rescheduling_raises_rescheduled_with_where_it_moved_from()
    {
        var appointment = Book();
        var (oldStaffMemberId, newStaffMemberId) = (appointment.StaffMemberId, Guid.NewGuid());
        appointment.ClearDomainEvents();

        appointment.Reschedule(newStaffMemberId, Start.AddHours(2), Start.AddHours(-1), Deadline);

        appointment.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<AppointmentRescheduled>().ShouldSatisfyAllConditions(
            e => e.StaffMemberId.ShouldBe(newStaffMemberId),
            e => e.StartUtc.ShouldBe(Start.AddHours(2)),
            e => e.PreviousStaffMemberId.ShouldBe(oldStaffMemberId),
            e => e.PreviousStartUtc.ShouldBe(Start),
            e => e.IsLate.ShouldBeTrue());
    }

    [Fact]
    public void Cancelling_raises_cancelled_flagged_late_inside_the_deadline()
    {
        var early = Book();
        var late = Book();

        early.Cancel(Now, Deadline);
        late.Cancel(Start.AddHours(-1), Deadline);

        early.DomainEvents.OfType<AppointmentCancelled>().ShouldHaveSingleItem().IsLate.ShouldBeFalse();
        late.DomainEvents.OfType<AppointmentCancelled>().ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.IsLate.ShouldBeTrue(),
            e => e.Status.ShouldBe(AppointmentStatus.Cancelled));
    }

    [Fact]
    public void Completing_and_marking_a_no_show_raise_their_events()
    {
        var completed = Book();
        var noShow = Book();

        completed.Complete(Start);
        noShow.MarkNoShow(Start);

        completed.DomainEvents.OfType<AppointmentCompleted>().ShouldHaveSingleItem().Status.ShouldBe(AppointmentStatus.Completed);
        noShow.DomainEvents.OfType<AppointmentMarkedNoShow>().ShouldHaveSingleItem().Status.ShouldBe(AppointmentStatus.NoShow);
    }

    [Fact]
    [Trait("Rule", "STS-006")]
    [Trait("Rule", "GST-009")]
    public void A_pending_booking_expires_only_once_past_its_expiry()
    {
        var appointment = Appointment.BookPending(Guid.NewGuid(), Guid.NewGuid(), Cleaning(), Guid.NewGuid(), Start, Now);
        appointment.ClearDomainEvents();
        var expiry = appointment.PendingExpiresAtUtc!.Value;

        appointment.Expire(expiry.AddSeconds(-1)).IsFailure.ShouldBeTrue();
        appointment.Expire(expiry).IsSuccess.ShouldBeTrue();

        appointment.Status.ShouldBe(AppointmentStatus.Expired);
        appointment.HasExpiredAt(expiry).ShouldBeTrue();
        appointment.IsActiveAt(Now).ShouldBeFalse();
        appointment.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<AppointmentExpired>().Status.ShouldBe(AppointmentStatus.Expired);
        appointment.Confirm(Now).Error.ShouldBe(BookingErrors.PendingExpired);
        appointment.Cancel(Now, Deadline).Error.ShouldBe(AppointmentErrors.InvalidStatusTransition);
    }

    [Fact]
    [Trait("Rule", "STS-006")]
    public void Only_a_pending_booking_expires()
    {
        var confirmed = Book();

        confirmed.Expire(Now.AddDays(1)).IsFailure.ShouldBeTrue();

        confirmed.Status.ShouldBe(AppointmentStatus.Confirmed);
    }

    [Fact]
    public void A_refused_change_raises_nothing()
    {
        var appointment = Book();
        appointment.ClearDomainEvents();

        appointment.Complete(Now).IsFailure.ShouldBeTrue(); // Not started yet (STS-003).
        appointment.Confirm(Now).IsFailure.ShouldBeTrue(); // Already confirmed.

        appointment.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    [Trait("Rule", "HIS-002")]
    public void A_history_entry_takes_the_events_id_and_who_made_the_change()
    {
        var appointment = Book();
        var userId = Guid.NewGuid();
        appointment.ClearDomainEvents();
        appointment.Reschedule(appointment.StaffMemberId, Start.AddHours(1), Now, Deadline);
        var moved = (AppointmentRescheduled)appointment.DomainEvents.Single();

        var entry = AppointmentHistoryEntry.For(moved, userId, TenantRole.Owner);

        entry.ShouldSatisfyAllConditions(
            e => e.Id.ShouldBe(moved.Id),
            e => e.Kind.ShouldBe(AppointmentHistoryKind.Rescheduled),
            e => e.PreviousStartUtc.ShouldBe(Start),
            e => e.StartUtc.ShouldBe(Start.AddHours(1)),
            e => e.IsLate.ShouldBeFalse(),
            e => e.ByUserId.ShouldBe(userId),
            e => e.ByRole.ShouldBe(TenantRole.Owner));
    }

    private static Appointment Book() =>
        Appointment.Book(Guid.NewGuid(), Guid.NewGuid(), Cleaning(), Guid.NewGuid(), Start, Now);

    private static Service Cleaning() =>
        Service.Create(Guid.NewGuid(), "Cleaning", TimeSpan.FromMinutes(45), TimeSpan.FromMinutes(15), 1_500m, Now);
}
