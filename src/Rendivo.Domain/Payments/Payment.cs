using Rendivo.Domain.Common;

namespace Rendivo.Domain.Payments;

public enum PaymentStatus
{
    /// <summary>To be paid through the provider's checkout before the booking expires (DEP-003).</summary>
    Due,

    Paid,

    /// <summary>Paid, and being refunded through the provider (DEP-005).</summary>
    Refunding,

    Refunded,

    /// <summary>No longer due: its booking was cancelled or expired before it was paid.</summary>
    Void,
}

/// <summary>A booking's deposit (F-046): one per booking that takes one, paid through the payment provider.</summary>
public sealed class Payment : Entity, ITenantOwned
{
    public const string Currency = "PHP";
    public const int ProviderMaxLength = 20;
    public const int ProviderReferenceMaxLength = 200;
    public const int CheckoutUrlMaxLength = 2000;

    private Payment(Guid id, Guid tenantId, Guid appointmentId, decimal amount, DateTime createdAtUtc)
        : base(id)
    {
        TenantId = tenantId;
        AppointmentId = appointmentId;
        Amount = amount;
        Status = PaymentStatus.Due;
        CreatedAtUtc = createdAtUtc;
    }

    // For EF Core.
    private Payment()
    {
    }

    public Guid TenantId { get; private set; }

    public Guid AppointmentId { get; private set; }

    /// <summary>In <see cref="Currency"/>, as the booking kept it (DEP-001).</summary>
    public decimal Amount { get; private set; }

    public PaymentStatus Status { get; private set; }

    /// <summary>The provider of its checkout, such as <c>Fake</c>; none until a checkout is started.</summary>
    public string? Provider { get; private set; }

    /// <summary>What the provider calls the checkout.</summary>
    public string? ProviderReference { get; private set; }

    /// <summary>Where the customer pays (DEP-003).</summary>
    public string? CheckoutUrl { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime? PaidAtUtc { get; private set; }

    public DateTime? RefundedAtUtc { get; private set; }

    /// <summary>Changes with every save; a change based on an older copy fails.</summary>
    public byte[] RowVersion { get; private set; } = [];

    public static Payment ForDeposit(Guid tenantId, Guid appointmentId, decimal amount, DateTime nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        return new Payment(NewId(), tenantId, appointmentId, amount, nowUtc);
    }

    /// <summary>Records the provider's checkout, where the customer pays (DEP-003).</summary>
    public void StartCheckout(string provider, string providerReference, string checkoutUrl)
    {
        if (Status != PaymentStatus.Due)
        {
            throw new InvalidOperationException($"A {Status} payment has no checkout.");
        }

        Provider = provider;
        ProviderReference = providerReference;
        CheckoutUrl = checkoutUrl;
    }

    /// <summary>
    /// The provider reports it paid (DEP-004). A void payment can still be paid, for example after its booking expired;
    /// it's then refunded (DEP-005).
    /// </summary>
    /// <returns>Whether this changed it: a payment already paid, or refunded, stays as it is.</returns>
    public bool MarkPaid(DateTime nowUtc)
    {
        if (Status is not (PaymentStatus.Due or PaymentStatus.Void))
        {
            return false;
        }

        Status = PaymentStatus.Paid;
        PaidAtUtc = nowUtc;
        return true;
    }

    /// <summary>Starts refunding a paid deposit in full, through the outbox (DEP-005).</summary>
    public void Refund(DateTime nowUtc)
    {
        if (Status != PaymentStatus.Paid)
        {
            throw new InvalidOperationException($"A {Status} payment can't be refunded.");
        }

        Status = PaymentStatus.Refunding;
        Raise(new DepositRefundDue(Id, TenantId, nowUtc));
    }

    /// <summary>The provider refunded it.</summary>
    public void MarkRefunded(DateTime nowUtc)
    {
        if (Status != PaymentStatus.Refunding)
        {
            throw new InvalidOperationException($"A {Status} payment isn't being refunded.");
        }

        Status = PaymentStatus.Refunded;
        RefundedAtUtc = nowUtc;
    }

    /// <summary>Its booking was cancelled or expired before it was paid: nothing is due any more.</summary>
    public void Void()
    {
        if (Status == PaymentStatus.Due)
        {
            Status = PaymentStatus.Void;
        }
    }
}

/// <summary>A paid deposit is to be refunded through the provider (DEP-005).</summary>
public sealed record DepositRefundDue(Guid PaymentId, Guid TenantId, DateTime OccurredAtUtc) : IDomainEvent, ITenantOwned
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
}

public static class PaymentErrors
{
    public static readonly Error NoDepositDue = Error.Conflict(
        "Payment.NoDepositDue", "There's no deposit to pay for this booking.");

    public static readonly Error WebhookInvalid = new(
        "Payment.WebhookInvalid", "The payment notification couldn't be verified.", ErrorKind.Validation);

    public static readonly Error ProviderUnavailable = new(
        "Payment.ProviderUnavailable", "Payments aren't available right now. Please try again in a moment.", ErrorKind.Unavailable);
}
