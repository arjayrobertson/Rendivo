using Rendivo.Domain.Common;

namespace Rendivo.Application.Abstractions.Payments;

/// <summary>What a checkout is for. The IDs come back in the provider's notifications, as metadata.</summary>
/// <param name="ExpiresAtUtc">When the booking stops holding its time; the checkout shouldn't outlive it.</param>
public sealed record CheckoutRequest(
    Guid TenantId,
    Guid AppointmentId,
    Guid PaymentId,
    decimal Amount,
    string Currency,
    string Description,
    DateTime ExpiresAtUtc);

/// <param name="ProviderReference">What the provider calls the checkout.</param>
/// <param name="CheckoutUrl">Where the customer pays.</param>
public sealed record CheckoutSession(string ProviderReference, string CheckoutUrl);

/// <summary>A verified notification from the provider that a deposit was paid (DEP-004).</summary>
public sealed record PaymentPaidNotification(Guid TenantId, Guid AppointmentId, Guid PaymentId, string ProviderReference);

/// <summary>
/// Takes payments (F-046, Q-14): its checkout, its signed notifications, and refunds. One provider serves the platform;
/// <c>Payments:Provider</c> chooses it.
/// </summary>
public interface IPaymentProvider
{
    /// <summary>Such as <c>Fake</c>.</summary>
    string Name { get; }

    /// <summary>The HTTP header the provider signs its notifications in.</summary>
    string SignatureHeader { get; }

    /// <exception cref="PaymentProviderException">The provider couldn't be reached or refused.</exception>
    Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Verifies and reads a notification: <c>Payment.WebhookInvalid</c> if it isn't signed by the provider or is too
    /// old, or no notification for an event that doesn't concern Rendivo.
    /// </summary>
    Result<PaymentPaidNotification?> ReadWebhook(string body, string? signature);

    /// <summary>Refunds a paid checkout in full (DEP-005).</summary>
    /// <exception cref="PaymentProviderException">The provider couldn't be reached or refused; the refund is retried.</exception>
    Task RefundAsync(string providerReference, decimal amount, CancellationToken cancellationToken);
}

public sealed class PaymentProviderException(string message, Exception? innerException = null) : Exception(message, innerException);
