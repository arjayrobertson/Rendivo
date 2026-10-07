using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Auth;
using Rendivo.Application.Booking;
using Rendivo.Application.Customers;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Tenants;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Customers;

[Trait("Feature", "F-049")]
[Trait("Feature", "F-041")]
public class CustomerAccountTests(SqlServerFixture sqlServer)
{
    private CapturedEmails Emails => sqlServer.Api.Emails;

    [Fact]
    [Trait("Rule", "AUTH-012")]
    public async Task A_customer_creates_an_account_at_a_business()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("customer");

        var session = await client.RegisterCustomerOkAsync(setup.Slug, email);
        var signedIn = await client.SignInAsync(email, setup.Slug);

        session.Tenant!.Role.ShouldBe(TenantRole.Customer);
        session.Tenant.Slug.ShouldBe(setup.Slug);
        TestApi.Claims(session.AccessToken)["role"].ShouldBe("Customer");
        signedIn.Tenant!.Role.ShouldBe(TenantRole.Customer);
    }

    [Fact]
    [Trait("Rule", "AUTH-012")]
    public async Task An_existing_account_joins_with_its_password_and_once()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var other = await CreateAsync(client);
        var email = TestApi.UniqueEmail("customer");
        await client.RegisterCustomerOkAsync(other.Slug, email);

        var wrongPassword = await client.RegisterCustomerAsync(setup.Slug, email, "not the password");
        var joined = await client.RegisterCustomerAsync(setup.Slug, email);
        var again = await client.RegisterCustomerAsync(setup.Slug, email);
        var owner = await client.RegisterCustomerAsync(setup.Slug, setup.Owner.User.Email);

        (await wrongPassword.ProblemCodeAsync()).ShouldBe("Auth.InvalidCredentials");
        joined.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await joined.ReadAsync<SessionResponse>()).Memberships.Count.ShouldBe(2);
        (await again.ProblemCodeAsync()).ShouldBe("Customer.AlreadyRegistered");
        (await owner.ProblemCodeAsync()).ShouldBe("Customer.AlreadyRegistered");
    }

    [Fact]
    [Trait("Rule", "AUTH-013")]
    [Trait("Rule", "STS-005")]
    public async Task An_unverified_customers_booking_waits_for_the_code_then_later_ones_are_confirmed()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("customer");
        var session = await client.RegisterCustomerOkAsync(setup.Slug, email);

        var first = await (await setup.BookAsCustomerAsync(client, session.AccessToken, At(9, 0))).ReadAsync<AppointmentResponse>();
        var verified = await setup.VerifyAsync(client, first.Id, Emails.LastCodeTo(email));
        var second = await setup.BookAsCustomerAsync(client, session.AccessToken, At(9, 0, Day.AddDays(1)));

        first.Status.ShouldBe(AppointmentStatus.Pending);
        verified.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await second.ReadAsync<AppointmentResponse>()).Status.ShouldBe(AppointmentStatus.Confirmed);
        CapturedEmails.CodeIn(Emails.LastTo(email)).ShouldBeEmpty(); // A confirmation, not a code.
    }

    [Fact]
    [Trait("Rule", "AUTH-013")]
    public async Task A_customer_sees_and_changes_bookings_once_their_email_is_verified()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("customer");
        var guestBooking = await setup.BookAndVerifyAsGuestAsync(client, Emails, At(9, 0), email);
        var session = await client.RegisterCustomerOkAsync(setup.Slug, email);

        var beforeVerifying = await client.SendAsync(HttpMethod.Get, $"/t/{setup.Slug}/my/appointments", token: session.AccessToken);
        var sent = await client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/my/email-verification", token: session.AccessToken);
        var confirmed = await client.SendAsync(
            HttpMethod.Post, $"/t/{setup.Slug}/my/email-verification/confirm", new { code = Emails.LastCodeTo(email) }, session.AccessToken);
        var list = await client.SendAsync(HttpMethod.Get, $"/t/{setup.Slug}/my/appointments", token: session.AccessToken);
        var cancel = await client.SendAsync(
            HttpMethod.Post, $"/t/{setup.Slug}/my/appointments/{guestBooking.Appointment.Id}/cancel", token: session.AccessToken);

        beforeVerifying.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await beforeVerifying.ProblemCodeAsync()).ShouldBe("Customer.EmailNotVerified");
        sent.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await confirmed.ReadAsync<EmailVerifiedResponse>()).Email.ShouldBe(email);
        (await list.ReadAsync<List<AppointmentResponse>>()).Select(appointment => appointment.Id).ShouldBe([guestBooking.Appointment.Id]);
        (await cancel.ReadAsync<AppointmentResponse>()).Status.ShouldBe(AppointmentStatus.Cancelled);
    }

    [Fact]
    [Trait("Rule", "AUTH-005")]
    public async Task A_customer_sees_only_their_own_bookings()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var someoneElses = await setup.BookOkAsync(client, At(9, 0));
        var email = TestApi.UniqueEmail("customer");
        var session = await client.RegisterCustomerOkAsync(setup.Slug, email);
        var mine = await (await setup.BookAsCustomerAsync(client, session.AccessToken, At(9, 0, Day.AddDays(1)))).ReadAsync<AppointmentResponse>();
        await setup.VerifyAsync(client, mine.Id, Emails.LastCodeTo(email));

        var other = await client.SendAsync(HttpMethod.Get, $"/t/{setup.Slug}/my/appointments/{someoneElses.Id}", token: session.AccessToken);
        var own = await client.SendAsync(HttpMethod.Get, $"/t/{setup.Slug}/my/appointments/{mine.Id}", token: session.AccessToken);
        var ownerList = await client.SendAsync(HttpMethod.Get, "/appointments", token: session.AccessToken);

        (await other.ProblemCodeAsync()).ShouldBe("Appointment.NotFound");
        own.StatusCode.ShouldBe(HttpStatusCode.OK);
        ownerList.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    [Trait("Rule", "AUTH-010")]
    public async Task A_token_for_another_business_is_refused_on_its_pages()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var other = await CreateAsync(client);
        var session = await client.RegisterCustomerOkAsync(other.Slug);

        var mine = await client.SendAsync(HttpMethod.Get, $"/t/{setup.Slug}/my/appointments", token: session.AccessToken);
        var publicPage = await client.SendAsync(HttpMethod.Get, $"/t/{setup.Slug}/services", token: session.AccessToken);
        var ownerToken = await client.SendAsync(HttpMethod.Get, $"/t/{setup.Slug}/my/appointments", token: setup.OwnerToken);

        mine.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await mine.ProblemCodeAsync()).ShouldBe("Auth.WrongTenant");
        publicPage.StatusCode.ShouldBe(HttpStatusCode.OK); // Public pages ignore the token.
        ownerToken.StatusCode.ShouldBe(HttpStatusCode.Forbidden); // Right business, but not a customer.
    }
}
