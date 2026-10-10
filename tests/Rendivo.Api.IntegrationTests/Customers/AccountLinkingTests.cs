using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Auth;
using Rendivo.Application.Booking;
using Rendivo.Domain.Tenants;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Customers;

/// <summary>Which businesses' customers join an account, per <c>Customers:AccountLinking</c> (GST-011).</summary>
[Trait("Feature", "F-045")]
[Trait("Rule", "GST-011")]
public class AccountLinkingTests(SqlServerFixture sqlServer)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task By_default_only_the_business_where_the_customer_registers_is_linked()
    {
        sqlServer.SkipIfUnavailable();
        var api = sqlServer.Api;
        using var client = api.CreateClient();
        var registeredAt = await CreateAsync(client);
        var bookedAt = await CreateAsync(client);
        var email = TestApi.UniqueEmail("customer");
        await bookedAt.BookAndVerifyAsGuestAsync(client, api.Emails, At(9, 0), email);

        await RegisterAndVerifyAsync(client, api.Emails, registeredAt, email);

        var session = await client.SignInAsync(email);
        session.Memberships.Select(membership => membership.Slug).ShouldBe([registeredAt.Slug]);
    }

    [Fact]
    public async Task With_all_businesses_verifying_an_account_links_every_business_with_its_email()
    {
        sqlServer.SkipIfUnavailable();
        await using var api = await LinkingEveryBusinessAsync();
        using var client = api.CreateClient();
        var registeredAt = await CreateAsync(client);
        var bookedAt = await CreateAsync(client);
        var email = TestApi.UniqueEmail("customer");
        var guestBooking = await bookedAt.BookAndVerifyAsGuestAsync(client, api.Emails, At(9, 0), email);

        await RegisterAndVerifyAsync(client, api.Emails, registeredAt, email);

        var session = await client.SignInAsync(email, bookedAt.Slug);
        session.Tenant!.Role.ShouldBe(TenantRole.Customer);
        var appointments = await client.SendAsync(HttpMethod.Get, $"/t/{bookedAt.Slug}/my/appointments", token: session.AccessToken);
        appointments.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await appointments.ReadAsync<List<AppointmentResponse>>()).Select(appointment => appointment.Id).ShouldBe([guestBooking.Appointment.Id]);
    }

    [Fact]
    public async Task With_all_businesses_a_guest_verified_after_the_account_is_linked_too()
    {
        sqlServer.SkipIfUnavailable();
        await using var api = await LinkingEveryBusinessAsync();
        using var client = api.CreateClient();
        var registeredAt = await CreateAsync(client);
        var bookedLaterAt = await CreateAsync(client);
        var email = TestApi.UniqueEmail("customer");
        await RegisterAndVerifyAsync(client, api.Emails, registeredAt, email);

        await bookedLaterAt.BookAndVerifyAsGuestAsync(client, api.Emails, At(9, 0), email);

        var session = await client.SignInAsync(email);
        session.Memberships.Select(membership => membership.Slug).ShouldBe([registeredAt.Slug, bookedLaterAt.Slug], ignoreOrder: true);
    }

    [Fact]
    [Trait("Rule", "AUTH-012")]
    public async Task With_all_businesses_an_account_isnt_linked_where_it_has_another_role()
    {
        sqlServer.SkipIfUnavailable();
        await using var api = await LinkingEveryBusinessAsync();
        using var client = api.CreateClient();
        var registeredAt = await CreateAsync(client);
        var worksAt = await CreateAsync(client);
        var email = TestApi.UniqueEmail("staff");
        var invitation = await client.InviteAsync(worksAt.OwnerToken, worksAt.StaffMember.Id);
        (await client.AcceptInvitationAsync(worksAt.Slug, invitation.Code, email)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await worksAt.BookOkAsync(client, At(9, 0), email); // The business's customer with the staff member's email.

        await RegisterAndVerifyAsync(client, api.Emails, registeredAt, email);

        var session = await client.SignInAsync(email, worksAt.Slug);
        session.Tenant!.Role.ShouldBe(TenantRole.Staff);
    }

    private async Task<RendivoApiFactory> LinkingEveryBusinessAsync() => new(
        await sqlServer.CreateMigratedDatabaseAsync("AllBusinesses"),
        settings: new Dictionary<string, string> { ["Customers:AccountLinking"] = "AllBusinesses" });

    /// <summary>Registers a customer account at the business and verifies its email with the emailed code.</summary>
    private static async Task<SessionResponse> RegisterAndVerifyAsync(HttpClient client, CapturedEmails emails, BookingSetup setup, string email)
    {
        var session = await client.RegisterCustomerOkAsync(setup.Slug, email);
        (await client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/my/email-verification", token: session.AccessToken))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        var confirmed = await client.SendAsync(
            HttpMethod.Post, $"/t/{setup.Slug}/my/email-verification/confirm", new { code = emails.LastCodeTo(email) }, session.AccessToken);
        confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync(CancellationToken));
        return session;
    }
}
