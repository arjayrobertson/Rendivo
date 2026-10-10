using System.Globalization;
using System.Net;
using Rendivo.Api.Errors;
using Rendivo.Api.RateLimiting;
using Rendivo.Api.Tenancy;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Payments;
using Rendivo.Application.Payments;
using Rendivo.Infrastructure.Payments;

namespace Rendivo.Api.Payments;

/// <summary>Deposits (F-046): paying a booking's deposit, the provider's notifications, and the fake provider's checkout.</summary>
internal static class PaymentEndpoints
{
    public const string WebhookPath = "/payments/webhook";

    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        var deposits = app.MapTenantRoute().MapGroup("/appointments").WithTags("Deposits");

        deposits.MapGet("/{appointmentId:guid}/deposit", Get)
            .AllowAnonymous()
            .RequirePublicRateLimit()
            .WithName("GetDeposit")
            .WithSummary("Get a booking's deposit")
            .WithDescription("Its amount and whether it's due, paid, or refunded; while it's due, where to pay it.")
            .Produces<DepositResponse>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        deposits.MapPost("/{appointmentId:guid}/deposit", StartCheckout)
            .AllowAnonymous()
            .RequirePublicRateLimit()
            .WithName("PayDeposit")
            .WithSummary("Pay a booking's deposit")
            .WithDescription(
                "Starts the payment provider's checkout, or returns the one already started: pay at `checkoutUrl` before "
                + "the booking expires. The booking is confirmed once the deposit is paid and its code, if any, entered.")
            .Produces<DepositResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status410Gone)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        // The provider's, signed rather than rate-limited: it may send many at once.
        app.MapPost(WebhookPath, Webhook)
            .AllowAnonymous()
            .WithTags("Deposits")
            .WithName("PaymentWebhook")
            .WithSummary("Receive a payment provider's notification")
            .WithDescription("For the payment provider only. Notifications must carry the provider's signature.")
            .Produces<PaymentWebhookResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ExcludeFromDescription();

        var fake = app.MapGroup("/payments/fake").WithTags("Fake payments");
        fake.MapGet("/{reference}", FakeCheckout)
            .AllowAnonymous()
            .RequirePublicRateLimit()
            .WithName("FakeCheckout")
            .WithSummary("The fake provider's checkout page")
            .WithDescription("A page with a button that pays the deposit. Nothing is charged.")
            .Produces(StatusCodes.Status200OK, contentType: "text/html")
            .ProducesProblem(StatusCodes.Status404NotFound);
        fake.MapPost("/{reference}/pay", FakePay)
            .AllowAnonymous()
            .RequirePublicRateLimit()
            .WithName("FakePay")
            .WithSummary("Pay at the fake provider's checkout")
            .WithDescription("Sends the signed notification a real provider would. Nothing is charged.")
            .Produces<PaymentWebhookResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> Get(Guid appointmentId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetDepositQuery(appointmentId), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> StartCheckout(Guid appointmentId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new StartDepositCheckoutCommand(appointmentId), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> Webhook(HttpRequest request, IPaymentProvider provider, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        // The signature covers the body exactly as sent.
        using var reader = new StreamReader(request.Body);
        var body = await reader.ReadToEndAsync(cancellationToken);
        var signature = request.Headers[provider.SignatureHeader].ToString();

        return (await dispatcher.Send(new HandlePaymentWebhookCommand(body, signature), cancellationToken)).ToHttpResult(TypedResults.Ok);
    }

    private static IResult FakeCheckout(string reference)
    {
        if (FakePaymentProvider.AmountOf(reference) is not { } amount)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: "There's no such checkout.");
        }

        var action = WebUtility.HtmlEncode($"/payments/fake/{Uri.EscapeDataString(reference)}/pay");
        var html = $$"""
            <!doctype html>
            <html lang="en">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Rendivo test checkout</title></head>
            <body style="font-family: system-ui, sans-serif; max-width: 28rem; margin: 3rem auto; padding: 0 1rem; color: #12302F; background: #FBF8F3">
              <h1 style="color: #0F6E6A">Test checkout</h1>
              <p>Deposit: <strong>PHP {{amount.ToString("N2", CultureInfo.InvariantCulture)}}</strong></p>
              <p>This is Rendivo's fake payment provider. Nothing is charged.</p>
              <form method="post" action="{{action}}"><button style="background: #C4411F; color: #fff; border: 0; padding: .75rem 1.5rem; border-radius: .5rem; font-size: 1rem">Pay the deposit</button></form>
            </body>
            </html>
            """;
        return TypedResults.Content(html, "text/html");
    }

    private static async Task<IResult> FakePay(string reference, FakePaymentProvider fake, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        if (fake.PaidNotification(reference) is not var (body, signature))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: "There's no such checkout.");
        }

        return (await dispatcher.Send(new HandlePaymentWebhookCommand(body, signature), cancellationToken)).ToHttpResult(TypedResults.Ok);
    }
}
