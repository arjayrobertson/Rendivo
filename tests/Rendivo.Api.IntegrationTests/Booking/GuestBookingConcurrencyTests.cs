using System.Net;
using Microsoft.EntityFrameworkCore;
using Rendivo.Api.IntegrationTests.Infrastructure;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Booking;

/// <summary>The guest promises of docs/specification.md § 7, tested with simultaneous requests against SQL Server.</summary>
public class GuestBookingConcurrencyTests(SqlServerFixture sqlServer)
{
    [Fact]
    [Trait("Rule", "CON-002")]
    [Trait("Rule", "GST-003")]
    public async Task Simultaneous_guest_bookings_with_different_staff_dont_exceed_the_limit()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var staff = new List<Guid> { setup.StaffMember.Id };
        for (var i = 0; i < 5; i++)
        {
            staff.Add((await setup.AddStaffMemberAsync(client)).Id);
        }

        for (var round = 0; round < 3; round++)
        {
            var email = TestApi.UniqueEmail("guest");
            var day = Day.AddDays(round);

            // Six staff members, so only the guest limit (1 a day) stands between these bookings.
            var responses = await Task.WhenAll(staff.Select(staffMemberId => setup.BookAsGuestAsync(client, At(9, 0, day), email, staffMemberId)));

            responses.Count(response => response.StatusCode == HttpStatusCode.Created).ShouldBe(1);
            foreach (var refused in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
            {
                (await refused.ProblemCodeAsync()).ShouldBe("Booking.RegistrationRequired");
            }
        }
    }

    [Fact]
    [Trait("Rule", "CON-007")]
    [Trait("Rule", "GST-010")]
    public async Task Simultaneous_code_requests_dont_exceed_the_send_limit()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");
        var pending = await setup.BookAsGuestOkAsync(client, At(9, 0), email);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
            client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/appointments/{pending.Id}/resend-code")));

        responses.Count(response => response.StatusCode == HttpStatusCode.OK).ShouldBe(2); // 3 in all, with the first.
        responses.Where(response => response.StatusCode != HttpStatusCode.OK).ShouldAllBe(response => response.StatusCode == HttpStatusCode.TooManyRequests);
        sqlServer.Api.Emails.To(email).Count.ShouldBe(3);
    }

    [Fact]
    [Trait("Rule", "GST-008")]
    public async Task Simultaneous_wrong_codes_all_count_as_attempts()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");
        var pending = await setup.BookAsGuestOkAsync(client, At(9, 0), email);
        var code = sqlServer.Api.Emails.LastCodeTo(email);
        var wrongCodes = Enumerable.Range(0, 20)
            .Select(i => ((int.Parse(code, System.Globalization.CultureInfo.InvariantCulture) + 1 + i) % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture));

        var responses = await Task.WhenAll(wrongCodes.Select(wrong => setup.VerifyAsync(client, pending.Id, wrong)));
        var right = await setup.VerifyAsync(client, pending.Id, code);

        // Guesses are taken one at a time, so only five are ever checked.
        var problems = await Task.WhenAll(responses.Select(response => response.ProblemCodeAsync()));
        problems.Count(problem => problem == "Verification.CodeInvalid").ShouldBe(4);
        problems.Count(problem => problem == "Verification.TooManyAttempts").ShouldBe(16);
        (await right.ProblemCodeAsync()).ShouldBe("Verification.TooManyAttempts");
        await using var db = sqlServer.CreateDbContext(tenantId: null);
        (await db.VerificationCodes.IgnoreQueryFilters().SingleAsync(c => c.AppointmentId == pending.Id, TestContext.Current.CancellationToken))
            .FailedAttempts.ShouldBe(5);
    }
}
