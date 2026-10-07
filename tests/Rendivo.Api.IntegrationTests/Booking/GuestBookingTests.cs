using System.Net;
using Microsoft.EntityFrameworkCore;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Booking;
using Rendivo.Domain.Booking;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Booking;

[Trait("Feature", "F-044")]
public class GuestBookingTests(SqlServerFixture sqlServer)
{
    private CapturedEmails Emails => sqlServer.Api.Emails;

    [Fact]
    [Trait("Rule", "GST-001")]
    [Trait("Rule", "GST-002")]
    public async Task A_guest_booking_is_pending_and_a_code_is_emailed()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");

        var before = DateTime.UtcNow;
        var response = await setup.BookAsGuestAsync(client, At(9, 0), $" {email.ToUpperInvariant()} ");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var appointment = await response.ReadAsync<AppointmentResponse>();
        appointment.Status.ShouldBe(AppointmentStatus.Pending);
        appointment.Customer.Email.ShouldBe(email);
        appointment.PendingExpiresAtUtc!.Value.ShouldBeInRange(before.AddMinutes(15).AddSeconds(-1), DateTime.UtcNow.AddMinutes(15));
        Emails.LastCodeTo(email).ShouldMatch(@"^\d{6}$");
    }

    [Fact]
    [Trait("Rule", "GST-009")]
    public async Task A_pending_booking_holds_its_time()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        await setup.BookAsGuestOkAsync(client, At(9, 0));

        var response = await setup.BookAsync(client, At(9, 0));

        (await response.ProblemCodeAsync()).ShouldBe("Booking.SlotUnavailable");
    }

    [Fact]
    [Trait("Rule", "GST-001")]
    public async Task A_guest_gives_a_name_email_and_phone()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);

        var response = await client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/appointments", new
        {
            serviceId = setup.Service.Id,
            staffMemberId = setup.StaffMember.Id,
            startUtc = At(9, 0),
            guest = new { name = " ", email = "not-an-email", phone = "" },
        });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ReadAsync<ValidationProblem>()).Errors.Keys.ShouldBe(["guest.name", "guest.email", "guest.phone"], ignoreOrder: true);
    }

    [Fact]
    [Trait("Rule", "GST-007")]
    [Trait("Rule", "GST-012")]
    public async Task The_right_code_confirms_the_booking_and_verifies_the_email()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");
        var pending = await setup.BookAsGuestOkAsync(client, At(9, 0), email);

        var response = await setup.VerifyAsync(client, pending.Id, Emails.LastCodeTo(email));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var verified = await response.ReadAsync<VerifiedAppointmentResponse>();
        verified.Appointment.Status.ShouldBe(AppointmentStatus.Confirmed);
        verified.Appointment.PendingExpiresAtUtc.ShouldBeNull();
        verified.ManageToken.ShouldNotBeNullOrWhiteSpace();
        await using var db = sqlServer.CreateDbContext(tenantId: null);
        var customer = await db.Customers.IgnoreQueryFilters().SingleAsync(c => c.Id == pending.Customer.Id, TestContext.Current.CancellationToken);
        customer.EmailVerifiedAtUtc.ShouldNotBeNull();
    }

    [Fact]
    [Trait("Rule", "GST-008")]
    public async Task Codes_are_stored_hashed_and_work_once()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");
        var pending = await setup.BookAsGuestOkAsync(client, At(9, 0), email);
        var code = Emails.LastCodeTo(email);

        await using var db = sqlServer.CreateDbContext(tenantId: null);
        var stored = await db.VerificationCodes.IgnoreQueryFilters().SingleAsync(c => c.AppointmentId == pending.Id, TestContext.Current.CancellationToken);
        var first = await setup.VerifyAsync(client, pending.Id, code);
        var again = await setup.VerifyAsync(client, pending.Id, code);

        stored.CodeHash.ShouldNotContain(code);
        stored.CodeHash.Length.ShouldBe(64);
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await again.ProblemCodeAsync()).ShouldBe("Appointment.InvalidStatusTransition");
    }

    [Fact]
    [Trait("Rule", "GST-008")]
    public async Task A_code_locks_after_five_wrong_attempts()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");
        var pending = await setup.BookAsGuestOkAsync(client, At(9, 0), email);
        var code = Emails.LastCodeTo(email);
        var wrong = code == "000000" ? "111111" : "000000";

        var codes = new List<string?>();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            codes.Add(await (await setup.VerifyAsync(client, pending.Id, wrong)).ProblemCodeAsync());
        }

        var right = await setup.VerifyAsync(client, pending.Id, code);

        codes.ShouldBe(["Verification.CodeInvalid", "Verification.CodeInvalid", "Verification.CodeInvalid", "Verification.CodeInvalid", "Verification.TooManyAttempts"]);
        right.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await right.ProblemCodeAsync()).ShouldBe("Verification.TooManyAttempts");
    }

    [Fact]
    [Trait("Rule", "GST-008")]
    public async Task An_expired_code_fails_and_a_new_one_replaces_it()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");
        var pending = await setup.BookAsGuestOkAsync(client, At(9, 0), email);
        var oldCode = Emails.LastCodeTo(email);
        await sqlServer.ExpireCodesAsync(pending.Id);

        var expired = await setup.VerifyAsync(client, pending.Id, oldCode);
        var resent = await client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/appointments/{pending.Id}/resend-code");
        var newCode = Emails.LastCodeTo(email);
        var withNew = await setup.VerifyAsync(client, pending.Id, newCode);

        expired.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await expired.ProblemCodeAsync()).ShouldBe("Verification.CodeExpired");
        resent.StatusCode.ShouldBe(HttpStatusCode.OK);
        Emails.To(email).Count.ShouldBe(3); // The first code, the new one, and the confirmation.
        withNew.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    [Trait("Rule", "GST-009")]
    public async Task An_expired_booking_frees_its_time_and_cant_be_verified()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");
        var pending = await setup.BookAsGuestOkAsync(client, At(9, 0), email);
        await sqlServer.ExpirePendingAsync(pending.Id);

        var verify = await setup.VerifyAsync(client, pending.Id, Emails.LastCodeTo(email));
        var resend = await client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/appointments/{pending.Id}/resend-code");
        var sameTime = await setup.BookAsync(client, At(9, 0));
        var sameDay = await setup.BookAsGuestAsync(client, At(10, 15), email);

        verify.StatusCode.ShouldBe(HttpStatusCode.Gone);
        (await verify.ProblemCodeAsync()).ShouldBe("Booking.PendingExpired");
        (await resend.ProblemCodeAsync()).ShouldBe("Booking.PendingExpired");
        sameTime.StatusCode.ShouldBe(HttpStatusCode.Created);
        sameDay.StatusCode.ShouldBe(HttpStatusCode.Created); // It no longer counts toward the guest limit.
    }

    [Fact]
    [Trait("Rule", "GST-003")]
    [Trait("Rule", "GST-005")]
    public async Task A_guest_holds_at_most_the_daily_limit_at_one_business()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var other = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");
        await setup.BookAsGuestOkAsync(client, At(9, 0), email); // The default limit is 1 a day.

        var sameDay = await setup.BookAsGuestAsync(client, At(10, 15), email);
        var nextDay = await setup.BookAsGuestAsync(client, At(10, 15, Day.AddDays(1)), email);
        var otherBusiness = await other.BookAsGuestAsync(client, At(10, 15), email);

        sameDay.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await sameDay.ProblemCodeAsync()).ShouldBe("Booking.RegistrationRequired");
        nextDay.StatusCode.ShouldBe(HttpStatusCode.Created);
        otherBusiness.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    [Trait("Rule", "GST-003")]
    public async Task The_limit_follows_the_setting_and_cancelled_bookings_dont_count()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var colleague = await setup.AddStaffMemberAsync(client);
        await setup.SetGuestLimitAsync(client, 2);
        var email = TestApi.UniqueEmail("guest");
        await setup.BookAsGuestOkAsync(client, At(9, 0), email);
        var second = await setup.BookAndVerifyAsGuestAsync(client, Emails, At(10, 15), email);

        var third = await setup.BookAsGuestAsync(client, At(9, 0), email, colleague.Id);
        await client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/appointments/{second.Appointment.Id}/cancel?token={second.ManageToken}");
        var afterCancelling = await setup.BookAsGuestAsync(client, At(9, 0), email, colleague.Id);

        (await third.ProblemCodeAsync()).ShouldBe("Booking.RegistrationRequired");
        afterCancelling.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    [Trait("Rule", "GST-004")]
    public async Task A_limit_of_zero_turns_guest_booking_off()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        await setup.SetGuestLimitAsync(client, 0);

        var response = await setup.BookAsGuestAsync(client, At(9, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await response.ProblemCodeAsync()).ShouldBe("Booking.GuestBookingDisabled");
    }

    [Fact]
    [Trait("Rule", "BKG-007")]
    public async Task Guest_bookings_follow_the_booking_rules()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);

        var offGrid = await setup.BookAsGuestAsync(client, At(9, 7));

        (await offGrid.ProblemCodeAsync()).ShouldBe("Booking.InvalidSlot");
    }

    [Fact]
    [Trait("Rule", "GST-010")]
    public async Task At_most_three_codes_go_to_one_email_in_15_minutes_at_any_business()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var other = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");
        var pending = await setup.BookAsGuestOkAsync(client, At(9, 0), email);
        await client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/appointments/{pending.Id}/resend-code");
        await client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/appointments/{pending.Id}/resend-code");

        var fourth = await client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/appointments/{pending.Id}/resend-code");
        var elsewhere = await other.BookAsGuestAsync(client, At(9, 0), email);

        fourth.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await fourth.ProblemCodeAsync()).ShouldBe("RateLimited");
        (await elsewhere.ProblemCodeAsync()).ShouldBe("RateLimited");
        Emails.To(email).Count.ShouldBe(3);
        (await other.BookAsync(client, At(9, 0))).StatusCode.ShouldBe(HttpStatusCode.Created); // The refused booking holds nothing.
    }

    [Fact]
    [Trait("Rule", "GST-010")]
    public async Task At_most_ten_codes_are_requested_from_one_IP_address_in_15_minutes()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var clientIp = TestClientAddress.NewAddress();

        var statuses = new List<HttpStatusCode>();
        for (var day = 0; day < 11; day++)
        {
            statuses.Add((await setup.BookAsGuestAsync(client, At(9, 0, Day.AddDays(day)), clientIp: clientIp)).StatusCode);
        }

        var otherAddress = await setup.BookAsGuestAsync(client, At(10, 15));

        statuses.Take(10).ShouldAllBe(status => status == HttpStatusCode.Created);
        statuses[10].ShouldBe(HttpStatusCode.TooManyRequests);
        otherAddress.StatusCode.ShouldBe(HttpStatusCode.Created);
    }
}
