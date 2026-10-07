using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Booking;
using Rendivo.Domain.Booking;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Booking;

/// <summary>Guests see, cancel, and reschedule their bookings through the link in the confirmation email (Q-04).</summary>
[Trait("Rule", "GST-012")]
public class ManageLinkTests(SqlServerFixture sqlServer)
{
    private CapturedEmails Emails => sqlServer.Api.Emails;

    [Fact]
    [Trait("Rule", "NTF-004")]
    public async Task The_confirmation_email_links_to_the_booking()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");
        var verified = await setup.BookAndVerifyAsGuestAsync(client, Emails, At(9, 0), email);

        var confirmation = Emails.LastTo(email);
        var token = CapturedEmails.ManageTokenIn(confirmation);
        var response = await client.SendAsync(HttpMethod.Get, $"/t/{setup.Slug}/appointments/{verified.Appointment.Id}?token={Uri.EscapeDataString(token)}");

        token.ShouldBe(verified.ManageToken);
        confirmation.TextBody.ShouldContain($"/t/{setup.Slug}/appointments/{verified.Appointment.Id}?token=");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.ReadAsync<AppointmentResponse>()).Status.ShouldBe(AppointmentStatus.Confirmed);
    }

    [Theory]
    [InlineData("wrong-token")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Without_the_right_token_the_booking_isnt_found(string? token)
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var verified = await setup.BookAndVerifyAsGuestAsync(client, Emails, At(9, 0));
        var appointment = $"/t/{setup.Slug}/appointments/{verified.Appointment.Id}";
        var query = token is null ? string.Empty : $"?token={token}";

        var get = await client.SendAsync(HttpMethod.Get, appointment + query);
        var cancel = await client.SendAsync(HttpMethod.Post, appointment + "/cancel" + query);

        (await get.ProblemCodeAsync()).ShouldBe("Appointment.NotFound");
        (await cancel.ProblemCodeAsync()).ShouldBe("Appointment.NotFound");
    }

    [Fact]
    public async Task A_link_works_only_at_its_own_business()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var other = await CreateAsync(client);
        var verified = await setup.BookAndVerifyAsGuestAsync(client, Emails, At(9, 0));

        var response = await client.SendAsync(HttpMethod.Get, $"/t/{other.Slug}/appointments/{verified.Appointment.Id}?token={verified.ManageToken}");

        (await response.ProblemCodeAsync()).ShouldBe("Appointment.NotFound");
    }

    [Fact]
    [Trait("Rule", "BKG-010")]
    public async Task A_guest_cancels_with_the_link()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var verified = await setup.BookAndVerifyAsGuestAsync(client, Emails, At(9, 0));

        var response = await client.SendAsync(
            HttpMethod.Post,
            $"/t/{setup.Slug}/appointments/{verified.Appointment.Id}/cancel?token={verified.ManageToken}",
            new { version = verified.Appointment.Version });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var cancelled = await response.ReadAsync<AppointmentResponse>();
        cancelled.Status.ShouldBe(AppointmentStatus.Cancelled);
        cancelled.IsLateCancellation.ShouldBeFalse();
        (await setup.BookAsync(client, At(9, 0))).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    [Trait("Rule", "BKG-012")]
    public async Task A_guest_reschedules_with_the_link()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var verified = await setup.BookAndVerifyAsGuestAsync(client, Emails, At(9, 0));
        var link = $"/t/{setup.Slug}/appointments/{verified.Appointment.Id}/reschedule?token={verified.ManageToken}";
        await setup.BookOkAsync(client, At(10, 15, Day.AddDays(1)));

        var taken = await client.SendAsync(HttpMethod.Post, link, new { startUtc = At(10, 0, Day.AddDays(1)) });
        var moved = await client.SendAsync(HttpMethod.Post, link, new { startUtc = At(9, 0, Day.AddDays(2)) });

        (await taken.ProblemCodeAsync()).ShouldBe("Booking.SlotUnavailable");
        moved.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await moved.ReadAsync<AppointmentResponse>()).StartUtc.ShouldBe(At(9, 0, Day.AddDays(2)));
    }

    [Fact]
    [Trait("Rule", "GST-006")]
    public async Task A_guest_cant_reschedule_onto_a_day_already_at_the_limit()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");
        var today = await setup.BookAndVerifyAsGuestAsync(client, Emails, At(9, 0), email);
        await setup.BookAndVerifyAsGuestAsync(client, Emails, At(9, 0, Day.AddDays(1)), email);
        var link = $"/t/{setup.Slug}/appointments/{today.Appointment.Id}/reschedule?token={today.ManageToken}";

        var ontoFullDay = await client.SendAsync(HttpMethod.Post, link, new { startUtc = At(10, 15, Day.AddDays(1)) });
        var withinSameDay = await client.SendAsync(HttpMethod.Post, link, new { startUtc = At(10, 15) });
        var byOwner = await client.SendAsync(
            HttpMethod.Post, $"/appointments/{today.Appointment.Id}/reschedule", new { startUtc = At(10, 15, Day.AddDays(1)) }, setup.OwnerToken);

        (await ontoFullDay.ProblemCodeAsync()).ShouldBe("Booking.RegistrationRequired");
        withinSameDay.StatusCode.ShouldBe(HttpStatusCode.OK); // Its own day: it doesn't count against itself.
        byOwner.StatusCode.ShouldBe(HttpStatusCode.OK); // An owner's move isn't a guest booking.
    }
}
