using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Booking;
using Rendivo.Application.Payments;
using Rendivo.Application.Scheduling;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Payments;
using Rendivo.Infrastructure.Payments;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Payments;

/// <summary>Deposits, paid through the fake payment provider (F-046).</summary>
public class DepositTests(SqlServerFixture sqlServer)
{
    private const decimal Deposit = 300m;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private CapturedEmails Emails => sqlServer.Api.Emails;

    private FakePaymentProvider Provider => sqlServer.Api.Services.GetRequiredService<FakePaymentProvider>();

    [Fact]
    [Trait("Rule", "DEP-001")]
    [Trait("Feature", "F-046")]
    public async Task An_owner_sets_a_deposit_of_up_to_the_price_and_bookings_keep_theirs()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateWithDepositAsync(client);

        var services = await (await client.SendAsync(HttpMethod.Get, $"/t/{setup.Slug}/services")).ReadAsync<List<PublicServiceResponse>>();
        services.ShouldHaveSingleItem().Deposit.ShouldBe(Deposit);

        var tooMuch = await SetDepositAsync(client, setup, setup.Service.Price + 1);
        (await tooMuch.ProblemCodeAsync()).ShouldBe("Validation");

        var booked = await setup.BookAsGuestOkAsync(client, At(9, 0));
        (await SetDepositAsync(client, setup, 100m)).StatusCode.ShouldBe(HttpStatusCode.OK);
        booked.DepositAmount.ShouldBe(Deposit);
        (await DepositAsync(client, setup, booked.Id)).Amount.ShouldBe(Deposit);
    }

    [Fact]
    [Trait("Rule", "DEP-002")]
    [Trait("Rule", "DEP-003")]
    [Trait("Rule", "DEP-004")]
    [Trait("Rule", "DEP-006")]
    public async Task A_guest_booking_is_confirmed_once_its_code_is_entered_and_its_deposit_paid()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateWithDepositAsync(client);
        var guest = TestApi.UniqueEmail("guest");

        var pending = await setup.BookAsGuestOkAsync(client, At(9, 0), guest);
        pending.ShouldSatisfyAllConditions(
            appointment => appointment.Status.ShouldBe(AppointmentStatus.Pending),
            appointment => appointment.DepositAmount.ShouldBe(Deposit),
            appointment => appointment.IsAwaitingCode.ShouldBeTrue(),
            appointment => appointment.IsAwaitingDeposit.ShouldBeTrue());
        var due = await DepositAsync(client, setup, pending.Id);
        (due.Status, due.CheckoutUrl).ShouldBe((PaymentStatus.Due, null));

        // The code first: still waiting for the deposit, so no manage link yet.
        var verified = await setup.VerifyAsync(client, pending.Id, Emails.LastCodeTo(guest));
        verified.StatusCode.ShouldBe(HttpStatusCode.OK, await verified.Content.ReadAsStringAsync(CancellationToken));
        var afterCode = await verified.ReadAsync<VerifiedAppointmentResponse>();
        afterCode.ManageToken.ShouldBeNull();
        afterCode.Appointment.ShouldSatisfyAllConditions(
            appointment => appointment.Status.ShouldBe(AppointmentStatus.Pending),
            appointment => appointment.IsAwaitingCode.ShouldBeFalse(),
            appointment => appointment.IsAwaitingDeposit.ShouldBeTrue());

        // The same checkout each time.
        var checkout = await StartCheckoutAsync(client, setup, pending.Id);
        checkout.CheckoutUrl.ShouldNotBeNull().ShouldContain("/payments/fake/fake_");
        (await StartCheckoutAsync(client, setup, pending.Id)).CheckoutUrl.ShouldBe(checkout.CheckoutUrl);
        var page = await client.GetAsync(new Uri(new Uri(checkout.CheckoutUrl).PathAndQuery, UriKind.Relative), CancellationToken);
        (await page.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("PHP 300.00");

        var paid = await PayAsync(client, checkout);

        paid.Handled.ShouldBeTrue();
        var deposit = await DepositAsync(client, setup, pending.Id);
        (deposit.Status, deposit.CheckoutUrl).ShouldBe((PaymentStatus.Paid, null));
        deposit.PaidAtUtc.ShouldNotBeNull();
        var confirmation = Emails.LastTo(guest);
        var booking = await client.SendAsync(
            HttpMethod.Get, $"/t/{setup.Slug}/appointments/{pending.Id}?token={Uri.EscapeDataString(CapturedEmails.ManageTokenIn(confirmation))}");
        (await booking.ReadAsync<AppointmentResponse>()).Status.ShouldBe(AppointmentStatus.Confirmed);
    }

    [Fact]
    [Trait("Rule", "DEP-002")]
    public async Task Paid_first_the_booking_is_confirmed_when_its_code_is_entered()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateWithDepositAsync(client);
        var guest = TestApi.UniqueEmail("guest");
        var pending = await setup.BookAsGuestOkAsync(client, At(9, 0), guest);

        await PayAsync(client, await StartCheckoutAsync(client, setup, pending.Id));
        var verified = await setup.VerifyAsync(client, pending.Id, Emails.LastCodeTo(guest));

        var confirmed = await verified.ReadAsync<VerifiedAppointmentResponse>();
        confirmed.Appointment.Status.ShouldBe(AppointmentStatus.Confirmed);
        confirmed.ManageToken.ShouldNotBeNull();
    }

    [Fact]
    [Trait("Rule", "DEP-002")]
    public async Task A_verified_customer_waits_only_for_the_deposit_and_owners_bookings_take_none()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateWithDepositAsync(client);
        var email = TestApi.UniqueEmail("customer");
        var session = await client.RegisterCustomerOkAsync(setup.Slug, email);
        (await client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/my/email-verification", token: session.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/my/email-verification/confirm", new { code = Emails.LastCodeTo(email) }, session.AccessToken))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        var booked = await (await setup.BookAsCustomerAsync(client, session.AccessToken, At(9, 0))).ReadAsync<AppointmentResponse>();
        (booked.Status, booked.IsAwaitingCode, booked.IsAwaitingDeposit).ShouldBe((AppointmentStatus.Pending, false, true));
        await PayAsync(client, await StartCheckoutAsync(client, setup, booked.Id));
        var mine = await (await client.SendAsync(HttpMethod.Get, $"/t/{setup.Slug}/my/appointments/{booked.Id}", token: session.AccessToken))
            .ReadAsync<AppointmentResponse>();
        mine.Status.ShouldBe(AppointmentStatus.Confirmed);
        CapturedEmails.ManageTokenIn(Emails.LastTo(email)).ShouldNotBeEmpty();

        var byOwner = await setup.BookOkAsync(client, At(10, 15));
        (byOwner.Status, byOwner.DepositAmount).ShouldBe((AppointmentStatus.Confirmed, 0m));
        var none = await client.SendAsync(HttpMethod.Get, $"/t/{setup.Slug}/appointments/{byOwner.Id}/deposit");
        (await none.ProblemCodeAsync()).ShouldBe("Payment.NoDepositDue");
    }

    [Fact]
    [Trait("Rule", "DEP-004")]
    public async Task Notifications_must_be_signed_recently_by_the_provider()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateWithDepositAsync(client);
        var pending = await setup.BookAsGuestOkAsync(client, At(9, 0));
        var checkout = await StartCheckoutAsync(client, setup, pending.Id);
        var (body, signature) = Provider.PaidNotification(ReferenceOf(checkout))!.Value;

        var unsigned = await PostWebhookAsync(client, body, signature: null);
        var forged = await PostWebhookAsync(client, body.Replace("payment.paid", "payment.paid ", StringComparison.Ordinal), signature);
        var old = await PostWebhookAsync(client, body, Provider.Sign(body, DateTimeOffset.UtcNow.AddMinutes(-6).ToUnixTimeSeconds()));

        foreach (var refused in new[] { unsigned, forged, old })
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await refused.ProblemCodeAsync()).ShouldBe("Payment.WebhookInvalid");
        }

        (await DepositAsync(client, setup, pending.Id)).Status.ShouldBe(PaymentStatus.Due);
        (await PostWebhookAsync(client, body, signature)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await DepositAsync(client, setup, pending.Id)).Status.ShouldBe(PaymentStatus.Paid);
    }

    [Fact]
    [Trait("Rule", "DEP-004")]
    [Trait("Rule", "CON-009")]
    public async Task A_payment_reported_many_times_at_once_is_recorded_once()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateWithDepositAsync(client);
        var guest = TestApi.UniqueEmail("guest");
        var pending = await setup.BookAsGuestOkAsync(client, At(9, 0), guest);
        (await setup.VerifyAsync(client, pending.Id, Emails.LastCodeTo(guest))).StatusCode.ShouldBe(HttpStatusCode.OK);
        var (body, signature) = Provider.PaidNotification(ReferenceOf(await StartCheckoutAsync(client, setup, pending.Id)))!.Value;

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => PostWebhookAsync(client, body, signature)));

        responses.ShouldAllBe(response => response.StatusCode == HttpStatusCode.OK);
        var handled = await Task.WhenAll(responses.Select(response => response.ReadAsync<PaymentWebhookResponse>()));
        handled.Count(result => result.Handled).ShouldBe(1);
        Emails.To(guest).Count(email => email.TextBody.Contains("token=", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Fact]
    [Trait("Rule", "DEP-005")]
    [Trait("Rule", "DEP-006")]
    public async Task A_deposit_is_refunded_when_its_booking_is_cancelled_on_time_and_kept_when_late()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateWithDepositAsync(client);
        var onTime = await BookAndPayAsync(client, setup, At(9, 0));

        (await client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/appointments/{onTime.Id}/cancel?token={Uri.EscapeDataString(onTime.ManageToken)}"))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await WaitForDepositAsync(client, setup, onTime.Id, PaymentStatus.Refunded)).RefundedAtUtc.ShouldNotBeNull();

        // A 30-day cancellation deadline makes the next cancellation late.
        await SetCancellationDeadlineAsync(client, setup, TimeSpan.FromDays(30));
        var late = await BookAndPayAsync(client, setup, At(10, 15));
        (await client.SendAsync(HttpMethod.Post, $"/appointments/{late.Id}/cancel", new { }, setup.OwnerToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await Task.Delay(500, CancellationToken);
        (await DepositAsync(client, setup, late.Id)).Status.ShouldBe(PaymentStatus.Paid);
    }

    [Fact]
    [Trait("Rule", "DEP-005")]
    [Trait("Rule", "GST-009")]
    public async Task A_deposit_paid_after_its_booking_expired_is_refunded_and_an_unpaid_one_is_void()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateWithDepositAsync(client);
        var expiring = await setup.BookAsGuestOkAsync(client, At(9, 0));
        var checkout = await StartCheckoutAsync(client, setup, expiring.Id);
        await sqlServer.ExpirePendingAsync(expiring.Id);

        (await client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/appointments/{expiring.Id}/deposit")).StatusCode.ShouldBe(HttpStatusCode.Gone);
        (await PayAsync(client, checkout)).Handled.ShouldBeTrue();

        await WaitForDepositAsync(client, setup, expiring.Id, PaymentStatus.Refunded);

        var unpaid = await setup.BookAsGuestOkAsync(client, At(10, 15));
        (await client.SendAsync(HttpMethod.Post, $"/appointments/{unpaid.Id}/cancel", new { }, setup.OwnerToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await WaitForDepositAsync(client, setup, unpaid.Id, PaymentStatus.Void);
    }

    /// <summary>The booking setup, its service taking a <see cref="Deposit"/>.</summary>
    private static async Task<BookingSetup> CreateWithDepositAsync(HttpClient client)
    {
        var setup = await CreateAsync(client);
        (await SetDepositAsync(client, setup, Deposit)).StatusCode.ShouldBe(HttpStatusCode.OK);
        return setup with { Service = setup.Service with { Deposit = Deposit } };
    }

    private static Task<HttpResponseMessage> SetDepositAsync(HttpClient client, BookingSetup setup, decimal deposit) =>
        client.SendAsync(HttpMethod.Put, $"/services/{setup.Service.Id}", new
        {
            name = setup.Service.Name,
            durationMinutes = setup.Service.DurationMinutes,
            bufferMinutes = setup.Service.BufferMinutes,
            price = setup.Service.Price,
            deposit,
        }, setup.OwnerToken);

    private static async Task SetCancellationDeadlineAsync(HttpClient client, BookingSetup setup, TimeSpan deadline)
    {
        var settings = await (await client.SendAsync(HttpMethod.Get, "/tenant/settings", token: setup.OwnerToken))
            .ReadAsync<Application.Tenants.TenantSettingsResponse>();
        (await client.SendAsync(HttpMethod.Put, "/tenant/settings", settings with { CancellationDeadlineMinutes = (int)deadline.TotalMinutes }, setup.OwnerToken))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static async Task<DepositResponse> DepositAsync(HttpClient client, BookingSetup setup, Guid appointmentId)
    {
        var response = await client.SendAsync(HttpMethod.Get, $"/t/{setup.Slug}/appointments/{appointmentId}/deposit");
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return await response.ReadAsync<DepositResponse>();
    }

    private static async Task<DepositResponse> WaitForDepositAsync(HttpClient client, BookingSetup setup, Guid appointmentId, PaymentStatus status)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var deposit = await DepositAsync(client, setup, appointmentId);
            if (deposit.Status == status)
            {
                return deposit;
            }

            DateTime.UtcNow.ShouldBeLessThan(deadline, $"The deposit is {deposit.Status}, not {status}.");
            await Task.Delay(100, CancellationToken);
        }
    }

    private static async Task<DepositResponse> StartCheckoutAsync(HttpClient client, BookingSetup setup, Guid appointmentId)
    {
        var response = await client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/appointments/{appointmentId}/deposit");
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return await response.ReadAsync<DepositResponse>();
    }

    /// <summary>Presses the fake checkout's button.</summary>
    private static async Task<PaymentWebhookResponse> PayAsync(HttpClient client, DepositResponse checkout)
    {
        var response = await client.SendAsync(HttpMethod.Post, $"/payments/fake/{ReferenceOf(checkout)}/pay");
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return await response.ReadAsync<PaymentWebhookResponse>();
    }

    private async Task<(Guid Id, string ManageToken)> BookAndPayAsync(HttpClient client, BookingSetup setup, DateTime startUtc)
    {
        var guest = TestApi.UniqueEmail("guest");
        var pending = await setup.BookAsGuestOkAsync(client, startUtc, guest);
        (await setup.VerifyAsync(client, pending.Id, Emails.LastCodeTo(guest))).StatusCode.ShouldBe(HttpStatusCode.OK);
        await PayAsync(client, await StartCheckoutAsync(client, setup, pending.Id));
        return (pending.Id, CapturedEmails.ManageTokenIn(Emails.LastTo(guest)));
    }

    private static Task<HttpResponseMessage> PostWebhookAsync(HttpClient client, string body, string? signature)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/payments/webhook")
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        if (signature is not null)
        {
            request.Headers.Add("Rendivo-Signature", signature);
        }

        return client.SendAsync(request, CancellationToken);
    }

    private static string ReferenceOf(DepositResponse checkout) => checkout.CheckoutUrl.ShouldNotBeNull().Split('/')[^1];
}
