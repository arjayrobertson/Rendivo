using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Notifications;
using Rendivo.Application.Abstractions.Payments;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Application.Booking;
using Rendivo.Application.Common;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Common;
using Rendivo.Domain.Payments;

namespace Rendivo.Application.Payments;

/// <summary>A booking's deposit, for whoever has the booking's ID (F-046).</summary>
public sealed record GetDepositQuery(Guid AppointmentId) : IQuery<DepositResponse>;

/// <summary>
/// Starts paying a booking's deposit, or returns the checkout already started (DEP-003): the customer pays at its
/// <c>CheckoutUrl</c>, and the booking is confirmed when the provider reports it paid.
/// </summary>
public sealed record StartDepositCheckoutCommand(Guid AppointmentId) : ICommand<DepositResponse>;

/// <summary>A notification from the payment provider, as received: its body and signature (DEP-004).</summary>
public sealed record HandlePaymentWebhookCommand(string Body, string? Signature) : ICommand<PaymentWebhookResponse>;

/// <param name="Amount">In <paramref name="Currency"/>.</param>
/// <param name="CheckoutUrl">Where to pay, while it's due and a checkout was started.</param>
public sealed record DepositResponse(
    Guid PaymentId,
    Guid AppointmentId,
    decimal Amount,
    string Currency,
    PaymentStatus Status,
    string? CheckoutUrl,
    DateTime? PaidAtUtc,
    DateTime? RefundedAtUtc)
{
    internal static DepositResponse From(Payment payment) => new(
        payment.Id,
        payment.AppointmentId,
        payment.Amount,
        Payment.Currency,
        payment.Status,
        payment.Status == PaymentStatus.Due ? payment.CheckoutUrl : null,
        payment.PaidAtUtc,
        payment.RefundedAtUtc);
}

/// <param name="Handled">Whether the notification changed a deposit; a repeated or unrelated one doesn't.</param>
public sealed record PaymentWebhookResponse(bool Handled);

internal sealed class GetDepositQueryHandler(IPaymentRepository payments) : IQueryHandler<GetDepositQuery, DepositResponse>
{
    public async Task<Result<DepositResponse>> Handle(GetDepositQuery query, CancellationToken cancellationToken) =>
        await payments.GetForAppointmentAsync(query.AppointmentId, cancellationToken) is { } payment
            ? DepositResponse.From(payment)
            : PaymentErrors.NoDepositDue;
}

internal sealed class StartDepositCheckoutCommandHandler(
    IAppointmentRepository appointments,
    IPaymentRepository payments,
    BookingTargets targets,
    IPaymentProvider provider,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<StartDepositCheckoutCommand, DepositResponse>
{
    public async Task<Result<DepositResponse>> Handle(StartDepositCheckoutCommand command, CancellationToken cancellationToken)
    {
        var appointment = await appointments.GetByIdAsync(command.AppointmentId, cancellationToken);
        if (appointment is null)
        {
            return AppointmentErrors.NotFound;
        }

        if (appointment.HasExpiredAt(timeProvider.GetUtcNow().UtcDateTime))
        {
            return BookingErrors.PendingExpired;
        }

        var payment = await payments.GetForAppointmentAsync(appointment.Id, cancellationToken);
        if (payment is not { Status: PaymentStatus.Due } || !appointment.IsAwaitingDeposit)
        {
            return PaymentErrors.NoDepositDue;
        }

        // The same checkout each time while it's due.
        if (payment.CheckoutUrl is not null)
        {
            return DepositResponse.From(payment);
        }

        var target = await targets.OfAsync(appointment, cancellationToken);
        CheckoutSession session;
        try
        {
            session = await provider.CreateCheckoutAsync(
                new CheckoutRequest(
                    appointment.TenantId,
                    appointment.Id,
                    payment.Id,
                    payment.Amount,
                    Payment.Currency,
                    $"Deposit for {target?.Service.Name ?? "a booking"} at {target?.Tenant.Name ?? "Rendivo"}",
                    appointment.PendingExpiresAtUtc!.Value),
                cancellationToken);
        }
        catch (PaymentProviderException)
        {
            return PaymentErrors.ProviderUnavailable;
        }

        payment.StartCheckout(provider.Name, session.ProviderReference, session.CheckoutUrl);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return DepositResponse.From(payment);
    }
}

/// <summary>
/// The provider reports a deposit paid (DEP-004). It's recorded once, however often and simultaneously it's reported:
/// attempts to confirm one booking, by code or payment, take a lock in turn (CON-009). A deposit paid while its booking
/// still holds its time confirms it once nothing else is awaited (DEP-002); one paid later is refunded (DEP-005).
/// </summary>
internal sealed class HandlePaymentWebhookCommandHandler(
    IPaymentProvider provider,
    ITenantSelector tenantSelector,
    IPaymentRepository payments,
    IAppointmentRepository appointments,
    BookingConfirmation confirmation,
    IBookingLocks locks,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<HandlePaymentWebhookCommand, PaymentWebhookResponse>
{
    public async Task<Result<PaymentWebhookResponse>> Handle(HandlePaymentWebhookCommand command, CancellationToken cancellationToken)
    {
        var read = provider.ReadWebhook(command.Body, command.Signature);
        if (read.IsFailure)
        {
            return read.Error;
        }

        if (read.Value is not { } paid)
        {
            return new PaymentWebhookResponse(Handled: false);
        }

        // The notification names its business, as the checkout's metadata.
        tenantSelector.Use(paid.TenantId);
        return await unitOfWork.InTransactionAsync<PaymentWebhookResponse>(
            async transactionToken =>
            {
                await locks.LockConfirmationAsync(paid.AppointmentId, transactionToken);

                var payment = await payments.GetByIdAsync(paid.PaymentId, transactionToken);
                var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
                if (payment is null || payment.AppointmentId != paid.AppointmentId || !payment.MarkPaid(nowUtc))
                {
                    return new PaymentWebhookResponse(Handled: false);
                }

                var appointment = (await appointments.GetByIdAsync(payment.AppointmentId, transactionToken))!;
                if (appointment.PayDeposit(nowUtc).IsSuccess)
                {
                    if (appointment.Status == AppointmentStatus.Confirmed)
                    {
                        await confirmation.IssueAsync(appointment, transactionToken);
                    }
                }
                else
                {
                    // The booking no longer holds its time, such as one expired or cancelled before this came.
                    payment.Refund(nowUtc);
                }

                await unitOfWork.SaveChangesAsync(transactionToken);
                return new PaymentWebhookResponse(Handled: true);
            },
            cancellationToken);
    }
}

/// <summary>
/// A cancelled booking's deposit is refunded when it was cancelled on time, and kept when late (DEP-005); one never paid
/// is no longer due. An expired booking's deposit is no longer due either.
/// </summary>
internal sealed class DepositPolicy(IPaymentRepository payments, IUnitOfWork unitOfWork)
    : IDomainEventHandler<AppointmentCancelled>,
        IDomainEventHandler<AppointmentExpired>
{
    public async Task HandleAsync(AppointmentCancelled domainEvent, EventActor actor, CancellationToken cancellationToken)
    {
        var payment = await payments.GetForAppointmentAsync(domainEvent.AppointmentId, cancellationToken);
        if (payment is null)
        {
            return;
        }

        // At least once (#75): a payment already refunding or refunded isn't refunded again.
        if (payment.Status == PaymentStatus.Paid && !domainEvent.IsLate)
        {
            payment.Refund(domainEvent.OccurredAtUtc);
        }

        payment.Void();
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task HandleAsync(AppointmentExpired domainEvent, EventActor actor, CancellationToken cancellationToken)
    {
        if (await payments.GetForAppointmentAsync(domainEvent.AppointmentId, cancellationToken) is { } payment)
        {
            payment.Void();
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }
}

/// <summary>Refunds a deposit through the provider; a failure is retried through the outbox (DEP-005, NTF-003).</summary>
internal sealed class DepositRefunder(IPaymentRepository payments, IPaymentProvider provider, IUnitOfWork unitOfWork, TimeProvider timeProvider)
    : IDomainEventHandler<DepositRefundDue>
{
    public async Task HandleAsync(DepositRefundDue domainEvent, EventActor actor, CancellationToken cancellationToken)
    {
        var payment = await payments.GetByIdAsync(domainEvent.PaymentId, cancellationToken);
        if (payment is not { Status: PaymentStatus.Refunding })
        {
            return;
        }

        // Throws while the provider can't refund, so the event is retried.
        await provider.RefundAsync(payment.ProviderReference ?? string.Empty, payment.Amount, cancellationToken);
        payment.MarkRefunded(timeProvider.GetUtcNow().UtcDateTime);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// What follows a booking's confirmation by its customer, by code or by payment: its manage link, emailed with the
/// confirmation (GST-012, NTF-004).
/// </summary>
internal sealed class BookingConfirmation(ICustomerRepository customers, BookingTargets targets, INotificationOutbox notifications)
{
    /// <returns>The manage link's secret, to return once.</returns>
    public async Task<string> IssueAsync(Appointment appointment, CancellationToken cancellationToken)
    {
        var (manageToken, manageTokenHash) = SecretTokens.Create();
        appointment.SetManageTokenHash(manageTokenHash);
        var customer = (await customers.GetByIdAsync(appointment.CustomerId, cancellationToken))!;
        if (await targets.OfAsync(appointment, cancellationToken) is { } target)
        {
            notifications.Add(new BookingConfirmedNotification(
                customer.Email.Value, customer.Name, target.Business, target.Details(appointment), manageToken));
        }

        return manageToken;
    }
}
