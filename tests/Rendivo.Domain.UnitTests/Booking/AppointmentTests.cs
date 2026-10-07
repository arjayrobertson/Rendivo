using Rendivo.Domain.Booking;
using Rendivo.Domain.Catalog;
using Rendivo.Domain.Common;
using Rendivo.Domain.Scheduling;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;

namespace Rendivo.Domain.UnitTests.Booking;

public class AppointmentTests
{
    private static readonly DateTime Now = new(2026, 10, 7, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Start = Now.AddDays(5);
    private static readonly TimeSpan Deadline = TimeSpan.FromHours(24);

    [Fact]
    [Trait("Rule", "BKG-008")]
    public void Booking_keeps_the_services_duration_buffer_and_price()
    {
        var appointment = Book();

        appointment.Status.ShouldBe(AppointmentStatus.Confirmed);
        appointment.EndUtc.ShouldBe(Start.AddMinutes(45));
        appointment.BlockedUntilUtc.ShouldBe(Start.AddMinutes(60));
        appointment.PriceAtBooking.ShouldBe(1_500m);
        appointment.IsActiveAt(Now).ShouldBeTrue();
    }

    [Fact]
    [Trait("Rule", "BKG-010")]
    public void Cancelling_inside_the_deadline_is_late()
    {
        var early = Book();
        var late = Book();

        early.Cancel(Start - Deadline - TimeSpan.FromMinutes(1), Deadline).IsSuccess.ShouldBeTrue();
        late.Cancel(Start - Deadline + TimeSpan.FromMinutes(1), Deadline).IsSuccess.ShouldBeTrue();

        early.IsLateCancellation.ShouldBeFalse();
        late.IsLateCancellation.ShouldBeTrue();
        late.IsActiveAt(Now).ShouldBeFalse();
    }

    [Fact]
    [Trait("Rule", "STS-001")]
    [Trait("Rule", "STS-002")]
    public void Final_statuses_dont_change()
    {
        var cancelled = Book();
        cancelled.Cancel(Now, Deadline);
        var completed = Book();
        completed.Complete(Start);

        Expect(cancelled.Cancel(Now, Deadline));
        Expect(cancelled.Complete(Start));
        Expect(cancelled.Reschedule(Guid.NewGuid(), Start.AddHours(1), Now, Deadline));
        Expect(completed.Cancel(Start, Deadline));
        Expect(completed.MarkNoShow(Start));

        static void Expect(Result result) => result.Error.ShouldBe(AppointmentErrors.InvalidStatusTransition);
    }

    [Fact]
    [Trait("Rule", "STS-003")]
    public void Completed_and_no_show_only_once_it_has_started()
    {
        var appointment = Book();

        appointment.Complete(Start.AddTicks(-1)).Error.ShouldBe(AppointmentErrors.InvalidStatusTransition);
        appointment.MarkNoShow(Start).IsSuccess.ShouldBeTrue();
        appointment.Status.ShouldBe(AppointmentStatus.NoShow);
    }

    [Fact]
    [Trait("Rule", "BKG-011")]
    [Trait("Rule", "BKG-013")]
    public void Rescheduling_keeps_the_length_and_flags_late_moves()
    {
        var appointment = Book();
        var staffMemberId = Guid.NewGuid();

        appointment.Reschedule(staffMemberId, Start.AddDays(1), Start.AddHours(-1), Deadline).IsSuccess.ShouldBeTrue();

        appointment.StaffMemberId.ShouldBe(staffMemberId);
        appointment.EndUtc.ShouldBe(Start.AddDays(1).AddMinutes(45));
        appointment.BlockedUntilUtc.ShouldBe(Start.AddDays(1).AddMinutes(60));
        appointment.IsLateReschedule.ShouldBeTrue();
    }

    [Fact]
    [Trait("Rule", "GST-002")]
    [Trait("Rule", "GST-009")]
    public void A_pending_booking_is_active_until_it_expires()
    {
        var pending = BookPending();

        pending.Status.ShouldBe(AppointmentStatus.Pending);
        pending.PendingExpiresAtUtc.ShouldBe(Now.AddMinutes(15));
        pending.IsActiveAt(Now.AddMinutes(14)).ShouldBeTrue();
        pending.IsActiveAt(Now.AddMinutes(15)).ShouldBeFalse();
        pending.HasExpiredAt(Now.AddMinutes(15)).ShouldBeTrue();
    }

    [Fact]
    [Trait("Rule", "GST-007")]
    [Trait("Rule", "GST-009")]
    public void A_pending_booking_is_confirmed_only_before_it_expires()
    {
        var inTime = BookPending();
        var tooLate = BookPending();

        inTime.Confirm(Now.AddMinutes(14)).IsSuccess.ShouldBeTrue();
        tooLate.Confirm(Now.AddMinutes(15)).Error.ShouldBe(BookingErrors.PendingExpired);
        inTime.Confirm(Now.AddMinutes(14)).Error.ShouldBe(AppointmentErrors.InvalidStatusTransition);

        inTime.Status.ShouldBe(AppointmentStatus.Confirmed);
        inTime.IsActiveAt(Now.AddDays(1)).ShouldBeTrue();
        tooLate.Status.ShouldBe(AppointmentStatus.Pending);
    }

    [Fact]
    [Trait("Rule", "STS-001")]
    public void A_pending_booking_can_be_cancelled_but_not_completed()
    {
        var pending = BookPending();

        pending.Complete(Start).Error.ShouldBe(AppointmentErrors.InvalidStatusTransition);
        pending.Cancel(Now, Deadline).IsSuccess.ShouldBeTrue();
        pending.Status.ShouldBe(AppointmentStatus.Cancelled);
    }

    private static Appointment Book() =>
        Appointment.Book(Guid.NewGuid(), Guid.NewGuid(), Cleaning(), Guid.NewGuid(), Start, Now);

    private static Appointment BookPending() =>
        Appointment.BookPending(Guid.NewGuid(), Guid.NewGuid(), Cleaning(), Guid.NewGuid(), Start, Now);

    private static Service Cleaning() =>
        Service.Create(Guid.NewGuid(), "Cleaning", TimeSpan.FromMinutes(45), TimeSpan.FromMinutes(15), 1_500m, Now);
}

public class BookingCheckTests
{
    private static readonly TimeZoneInfo PlusEight = TimeZoneInfo.CreateCustomTimeZone("Test/PlusEight", TimeSpan.FromHours(8), "+8", "+8");
    private static readonly DateOnly Monday = new(2026, 10, 19);
    private static readonly DateTime Now = new(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);

    [Theory]
    [Trait("Rule", "BKG-001")]
    [Trait("Rule", "BKG-007")]
    [InlineData(9, 0, null)]
    [InlineData(9, 7, "Booking.InvalidSlot")]
    [InlineData(11, 30, "Booking.OutsideWorkingHours")]
    [InlineData(7, 0, "Booking.OutsideWorkingHours")]
    public void A_start_must_be_a_slot_inside_working_hours(int hour, int minute, string? code)
    {
        Availability.CheckBooking(Check(Local(hour, minute)))?.Code.ShouldBe(code);
    }

    [Fact]
    [Trait("Rule", "BKG-003")]
    [Trait("Rule", "BKG-002")]
    public void Time_off_and_other_appointments_block_with_the_buffer()
    {
        var timeOff = new BusyPeriod(Local(10, 0), Local(11, 0));
        var appointment = new BusyPeriod(Local(10, 0), Local(10, 30));

        // A 30-minute service with a 15-minute buffer: 09:30 is blocked until 10:15; 09:15 until exactly 10:00.
        Availability.CheckBooking(Check(Local(9, 30), timeOff: [timeOff]))!.Code.ShouldBe("Booking.StaffUnavailable");
        Availability.CheckBooking(Check(Local(9, 30), appointments: [appointment]))!.Code.ShouldBe("Booking.SlotUnavailable");
        Availability.CheckBooking(Check(Local(9, 15), timeOff: [timeOff], appointments: [appointment])).ShouldBeNull();
    }

    [Fact]
    [Trait("Rule", "BKG-005")]
    [Trait("Rule", "BKG-006")]
    public void The_lead_time_and_booking_window_come_first()
    {
        Availability.CheckBooking(Check(Local(9, 0), now: Local(8, 0)))!.Message.ShouldBe("Bookings must be made at least 2 hours ahead.");
        Availability.CheckBooking(Check(Local(9, 0), now: Local(9, 0).AddDays(-61)))!.Message.ShouldBe("Bookings can be made up to 60 days ahead.");
    }

    private static BookingCheck Check(DateTime startUtc, BusyPeriod[]? timeOff = null, BusyPeriod[]? appointments = null, DateTime? now = null) =>
        new(
            startUtc,
            PlusEight,
            [new WorkingHoursRange(DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(12, 0))],
            TimeSpan.FromMinutes(30),
            TimeSpan.FromMinutes(15),
            BookingPolicy.Default,
            timeOff ?? [],
            appointments ?? [],
            now ?? Now);

    private static DateTime Local(int hour, int minute) =>
        Monday.ToDateTime(new TimeOnly(hour, minute), DateTimeKind.Utc).AddHours(-8);
}
