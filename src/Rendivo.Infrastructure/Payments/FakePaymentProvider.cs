using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rendivo.Application.Abstractions.Payments;
using Rendivo.Domain.Common;
using Rendivo.Domain.Payments;

namespace Rendivo.Infrastructure.Payments;

/// <summary>The <c>Payments</c> configuration section (F-046).</summary>
public sealed class PaymentOptions
{
    public const string SectionName = "Payments";

    public const string FakeProvider = "Fake";

    /// <summary>The payment provider. Only <c>Fake</c> exists until a real one is chosen (Q-14).</summary>
    public string Provider { get; set; } = FakeProvider;

    /// <summary>
    /// The secret notifications are signed with (DEP-004). Development has one in appsettings.Development.json; every
    /// other environment must set it, for example with the <c>Payments__WebhookSecret</c> environment variable.
    /// </summary>
    public string WebhookSecret { get; set; } = string.Empty;

    /// <summary>The fake checkout's address, with <c>{reference}</c> for the checkout.</summary>
    public string FakeCheckoutUrl { get; set; } = "http://localhost:5005/payments/fake/{reference}";

    /// <summary>How old a notification may be, against replays.</summary>
    public static readonly TimeSpan SignatureTolerance = TimeSpan.FromMinutes(5);
}

/// <summary>
/// Pretends to take payments (decision #100). Its checkout is a page of the API with a button that pays: it sends the
/// notification a real provider would, signed the same way, so everything after the checkout is what a real provider
/// exercises. Refunds succeed at once. Nothing is charged.
/// </summary>
/// <remarks>
/// A reference names the business, booking, and payment, as a real provider's metadata would:
/// <c>fake_{tenantId}_{appointmentId}_{paymentId}_{centavos}</c>. Notifications are signed like Stripe's: the header
/// <c>Rendivo-Signature: t={unix seconds},v1={hex HMAC-SHA256 of "{t}.{body}"}</c>.
/// </remarks>
public sealed partial class FakePaymentProvider(IOptions<PaymentOptions> options, TimeProvider timeProvider, ILogger<FakePaymentProvider> logger)
    : IPaymentProvider
{
    public const string PaidEventType = "payment.paid";

    public string Name => PaymentOptions.FakeProvider;

    public string SignatureHeader => "Rendivo-Signature";

    public Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken)
    {
        var centavos = decimal.ToInt64(request.Amount * 100);
        var reference = $"fake_{request.TenantId:N}_{request.AppointmentId:N}_{request.PaymentId:N}_{centavos}";
        var url = options.Value.FakeCheckoutUrl.Replace("{reference}", reference, StringComparison.Ordinal);
        return Task.FromResult(new CheckoutSession(reference, url));
    }

    public Result<PaymentPaidNotification?> ReadWebhook(string body, string? signature)
    {
        if (!HasValidSignature(body, signature))
        {
            return PaymentErrors.WebhookInvalid;
        }

        try
        {
            var notification = JsonSerializer.Deserialize<FakeEvent>(body, JsonSerializerOptions.Web);
            if (notification?.Type != PaidEventType)
            {
                return Result<PaymentPaidNotification?>.Success(null);
            }

            return TryReadReference(notification.Data?.Reference, out var checkout)
                ? new PaymentPaidNotification(checkout.TenantId, checkout.AppointmentId, checkout.PaymentId, notification.Data!.Reference!)
                : PaymentErrors.WebhookInvalid;
        }
        catch (JsonException)
        {
            return PaymentErrors.WebhookInvalid;
        }
    }

    public Task RefundAsync(string providerReference, decimal amount, CancellationToken cancellationToken)
    {
        LogRefunded(amount, providerReference);
        return Task.CompletedTask;
    }

    /// <summary>What the fake checkout's button sends: the provider's notification that the checkout was paid.</summary>
    /// <returns>The body and its signature header, or none for a reference that isn't a fake checkout's.</returns>
    public (string Body, string Signature)? PaidNotification(string reference)
    {
        if (!TryReadReference(reference, out _))
        {
            return null;
        }

        var body = JsonSerializer.Serialize(
            new FakeEvent($"evt_{Guid.NewGuid():N}", PaidEventType, new FakeEventData(reference)), JsonSerializerOptions.Web);
        return (body, Sign(body, timeProvider.GetUtcNow().ToUnixTimeSeconds()));
    }

    /// <summary>The amount a fake checkout asks for, for its page.</summary>
    public static decimal? AmountOf(string reference) =>
        TryReadReference(reference, out var checkout) ? checkout.Centavos / 100m : null;

    internal string Sign(string body, long unixSeconds) =>
        $"t={unixSeconds},v1={Convert.ToHexStringLower(Hmac(unixSeconds, body))}";

    private bool HasValidSignature(string body, string? signature)
    {
        var parts = (signature ?? string.Empty).Split(',', StringSplitOptions.TrimEntries)
            .Select(part => part.Split('=', 2))
            .Where(pair => pair.Length == 2)
            .ToDictionary(pair => pair[0], pair => pair[1]);
        if (!parts.TryGetValue("t", out var t) || !long.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var unixSeconds)
            || !parts.TryGetValue("v1", out var v1))
        {
            return false;
        }

        var age = timeProvider.GetUtcNow() - DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        if (age.Duration() > PaymentOptions.SignatureTolerance)
        {
            return false;
        }

        byte[] given;
        try
        {
            given = Convert.FromHexString(v1);
        }
        catch (FormatException)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(given, Hmac(unixSeconds, body));
    }

    private byte[] Hmac(long unixSeconds, string body) =>
        HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(options.Value.WebhookSecret),
            Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{unixSeconds}.{body}")));

    private static bool TryReadReference(string? reference, out FakeCheckout checkout)
    {
        checkout = default;
        var parts = reference?.Split('_') ?? [];
        if (parts is not ["fake", var tenant, var appointment, var payment, var centavos]
            || !Guid.TryParseExact(tenant, "N", out var tenantId)
            || !Guid.TryParseExact(appointment, "N", out var appointmentId)
            || !Guid.TryParseExact(payment, "N", out var paymentId)
            || !long.TryParse(centavos, NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
        {
            return false;
        }

        checkout = new FakeCheckout(tenantId, appointmentId, paymentId, amount);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Fake payment provider refunded {Amount} PHP of checkout {Reference}")]
    private partial void LogRefunded(decimal amount, string reference);

    private readonly record struct FakeCheckout(Guid TenantId, Guid AppointmentId, Guid PaymentId, long Centavos);

    private sealed record FakeEvent(string Id, string Type, FakeEventData? Data);

    private sealed record FakeEventData(string? Reference);
}
