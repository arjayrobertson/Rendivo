using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Booking;
using Rendivo.Domain.Booking;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Notifications;

[Trait("Feature", "F-050")]
public class EmailTests(SqlServerFixture sqlServer)
{
    private CapturedEmails Emails => sqlServer.Api.Emails;

    [Fact]
    [Trait("Rule", "NTF-001")]
    public async Task The_code_email_has_the_code_its_local_expiry_the_booking_and_the_logo()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");

        await setup.BookAsGuestOkAsync(client, At(9, 0), email);

        var sent = Emails.LastTo(email);
        var code = CapturedEmails.CodeIn(sent);
        var manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");
        var expiresAround = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow.AddMinutes(10), manila);
        sent.ShouldSatisfyAllConditions(
            e => e.Subject.ShouldBe($"{code} is your code to confirm your booking at Clinic {setup.Slug}"),
            e => e.HtmlBody.ShouldContain(code),
            e => e.TextBody.ShouldContain(code),
            e => e.TextBody.ShouldContain("(Asia/Manila time)"),
            e => e.TextBody.ShouldContain(Day.ToDateTime(TimeOnly.MinValue).ToString("dddd, d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture) + ", 9:00 AM to 10:00 AM"),
            e => e.TextBody.ShouldContain(setup.Service.Name),
            e => e.TextBody.ShouldContain(setup.StaffMember.DisplayName),
            e => e.TextBody.ShouldContain("PHP 1,200.00"),
            e => e.HtmlBody.ShouldContain("src=\"cid:logo@rendivo\""),
            e => e.InlineImages.ShouldHaveSingleItem().MediaType.ShouldBe("image/png"));

        // The expiry is shown as a Manila time, give or take the minute the booking took.
        var shown = new[] { expiresAround.AddMinutes(-1), expiresAround, expiresAround.AddMinutes(1) }
            .Select(time => time.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture));
        shown.ShouldContain(time => sent.TextBody.Contains($"It expires at {time}", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Rule", "NTF-005")]
    public async Task A_failed_email_doesnt_undo_the_booking()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");
        Emails.FailFor(email);

        var response = await setup.BookAsGuestAsync(client, At(9, 0), email);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await response.ReadAsync<AppointmentResponse>()).Status.ShouldBe(AppointmentStatus.Pending);
        Emails.To(email).ShouldBeEmpty();
    }
}
