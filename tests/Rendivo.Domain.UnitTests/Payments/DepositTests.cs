using Rendivo.Domain.Booking;
using Rendivo.Domain.Catalog;
using Rendivo.Domain.Common;
using Rendivo.Domain.Payments;

namespace Rendivo.Domain.UnitTests.Payments;

public class DepositTests
{
    private static readonly DateTime Now = new(2026, 10, 7, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Start = Now.AddDays(5);

    [Theory]
    [Trait("Rule", "DEP-001")]
    [InlineData(-1)]
    [InlineData(1_500.01)]
    [InlineData(10.001)]
    public void A_deposit_is_none_up_to_the_price_with_at_most_two_decimals(decimal deposit)
    {
        Should.NotThrow(() => Cleaning(deposit: 0m));
        Should.NotThrow(() => Cleaning(deposit: 1_500m));
        Should.Throw<ArgumentOutOfRangeException>(() => Cleaning(deposit));
    }

    [Fact]
    [Trait("Rule", "DEP-002")]
    public void A_booking_waits_for_its_code_and_its_deposit_and_is_confirmed_by_the_last()
    {
        var appointment = BookForCustomer(deposit: 300m, mustVerifyEmail: true);
        (appointment.Status, appointment.DepositAmount, appointment.IsAwaitingCode, appointment.IsAwaitingDeposit)
            .ShouldBe((AppointmentStatus.Pending, 300m, true, true));
        appointment.ClearDomainEvents();

        appointment.PayDeposit(Now.AddMinutes(1)).IsSuccess.ShouldBeTrue();
        appointment.Status.ShouldBe(AppointmentStatus.Pending);
        appointment.DomainEvents.ShouldBeEmpty();
        appointment.PayDeposit(Now.AddMinutes(2)).Error.ShouldBe(AppointmentErrors.InvalidStatusTransition);

        appointment.Confirm(Now.AddMinutes(3)).IsSuccess.ShouldBeTrue();
        appointment.Status.ShouldBe(AppointmentStatus.Confirmed);
        appointment.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<AppointmentConfirmed>();
    }

    [Fact]
    [Trait("Rule", "DEP-002")]
    public void Without_a_deposit_or_code_a_customer_booking_is_confirmed_and_owners_bookings_take_none()
    {
        BookForCustomer(deposit: 0m, mustVerifyEmail: false).Status.ShouldBe(AppointmentStatus.Confirmed);

        var verified = BookForCustomer(deposit: 300m, mustVerifyEmail: false);
        (verified.Status, verified.IsAwaitingCode).ShouldBe((AppointmentStatus.Pending, false));
        verified.Confirm(Now).Error.ShouldBe(AppointmentErrors.InvalidStatusTransition);

        var byOwner = Appointment.Book(Guid.NewGuid(), Guid.NewGuid(), Cleaning(300m), Guid.NewGuid(), Start, Now);
        (byOwner.Status, byOwner.DepositAmount).ShouldBe((AppointmentStatus.Confirmed, 0m));
    }

    [Fact]
    [Trait("Rule", "DEP-002")]
    [Trait("Rule", "GST-009")]
    public void A_deposit_paid_after_the_booking_expired_doesnt_confirm_it()
    {
        var appointment = BookForCustomer(deposit: 300m, mustVerifyEmail: false);

        appointment.PayDeposit(Now + Appointment.PendingLifetime).Error.ShouldBe(BookingErrors.PendingExpired);
        appointment.Status.ShouldBe(AppointmentStatus.Pending);
    }

    [Fact]
    [Trait("Rule", "DEP-004")]
    [Trait("Rule", "DEP-005")]
    public void A_payment_is_paid_once_and_refunded_only_once_paid()
    {
        var payment = Payment.ForDeposit(Guid.NewGuid(), Guid.NewGuid(), 300m, Now);
        Should.Throw<InvalidOperationException>(() => payment.Refund(Now));

        payment.MarkPaid(Now).ShouldBeTrue();
        payment.MarkPaid(Now.AddMinutes(1)).ShouldBeFalse();
        payment.PaidAtUtc.ShouldBe(Now);

        payment.Refund(Now);
        payment.Status.ShouldBe(PaymentStatus.Refunding);
        payment.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<DepositRefundDue>().PaymentId.ShouldBe(payment.Id);
        payment.MarkPaid(Now).ShouldBeFalse();
        payment.MarkRefunded(Now);
        payment.Status.ShouldBe(PaymentStatus.Refunded);
    }

    [Fact]
    [Trait("Rule", "DEP-005")]
    public void Only_a_payment_still_due_becomes_void_and_a_void_one_can_still_be_paid()
    {
        var paid = Payment.ForDeposit(Guid.NewGuid(), Guid.NewGuid(), 300m, Now);
        paid.MarkPaid(Now);
        paid.Void();
        paid.Status.ShouldBe(PaymentStatus.Paid);

        var due = Payment.ForDeposit(Guid.NewGuid(), Guid.NewGuid(), 300m, Now);
        due.Void();
        due.Status.ShouldBe(PaymentStatus.Void);
        due.MarkPaid(Now).ShouldBeTrue();
    }

    private static Appointment BookForCustomer(decimal deposit, bool mustVerifyEmail) =>
        Appointment.BookForCustomer(Guid.NewGuid(), Guid.NewGuid(), Cleaning(deposit), Guid.NewGuid(), Start, Now, mustVerifyEmail);

    private static Service Cleaning(decimal deposit) =>
        Service.Create(Guid.NewGuid(), "Cleaning", TimeSpan.FromMinutes(45), TimeSpan.FromMinutes(15), 1_500m, Now, deposit);
}
