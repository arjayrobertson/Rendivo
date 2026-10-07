using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Booking;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Booking;

/// <summary>The promises of docs/specification.md § 7, tested with simultaneous requests against SQL Server.</summary>
public class BookingConcurrencyTests(SqlServerFixture sqlServer)
{
    [Fact]
    [Trait("Rule", "CON-001")]
    [Trait("Rule", "BKG-009")]
    [Trait("Rule", "AVL-007")]
    public async Task Of_20_simultaneous_bookings_for_one_slot_exactly_one_succeeds()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => setup.BookAsync(client, At(9, 0))));

        responses.Count(response => response.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        foreach (var refused in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await refused.ProblemCodeAsync()).ShouldBe("Booking.SlotUnavailable");
        }
    }

    [Fact]
    [Trait("Rule", "CON-001")]
    public async Task Simultaneous_overlapping_bookings_never_both_succeed()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var starts = Enumerable.Range(0, 9).Select(i => At(9, 0).AddMinutes(15 * i)).ToList(); // 09:00 to 11:00

        var responses = await Task.WhenAll(starts.Concat(starts).Select(start => setup.BookAsync(client, start)));
        var booked = await Task.WhenAll(responses
            .Where(response => response.StatusCode == HttpStatusCode.Created)
            .Select(response => response.ReadAsync<AppointmentResponse>()));

        booked.ShouldNotBeEmpty();
        var ordered = booked.OrderBy(appointment => appointment.StartUtc).ToList();
        ordered.Zip(ordered.Skip(1)).ShouldAllBe(pair => pair.First.BlockedUntilUtc <= pair.Second.StartUtc);
        responses.Where(response => response.StatusCode != HttpStatusCode.Created)
            .ShouldAllBe(response => response.StatusCode == HttpStatusCode.Conflict);
    }

    [Fact]
    [Trait("Rule", "CON-003")]
    public async Task Simultaneous_reschedules_in_opposite_directions_dont_deadlock()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var nextDay = Day.AddDays(1);
        var first = await setup.BookOkAsync(client, At(9, 0));
        var second = await setup.BookOkAsync(client, At(9, 0, nextDay));

        // Each round moves the two appointments towards each other's day at once, so each request locks both days.
        var outcomes = new List<HttpStatusCode>();
        for (var round = 0; round < 6; round++)
        {
            var minutes = 15 * (round % 4);
            var responses = await Task.WhenAll(
                client.SendAsync(HttpMethod.Post, $"/appointments/{first.Id}/reschedule", new { startUtc = At(10, 15, nextDay).AddMinutes(minutes) }, setup.OwnerToken),
                client.SendAsync(HttpMethod.Post, $"/appointments/{second.Id}/reschedule", new { startUtc = At(10, 15).AddMinutes(minutes) }, setup.OwnerToken));
            outcomes.AddRange(responses.Select(response => response.StatusCode));
        }

        outcomes.ShouldAllBe(status => status == HttpStatusCode.OK || status == HttpStatusCode.Conflict);
        outcomes.ShouldContain(HttpStatusCode.OK);
    }

    [Fact]
    [Trait("Rule", "CON-004")]
    public async Task Two_simultaneous_changes_to_one_appointment_dont_both_succeed()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);

        for (var round = 0; round < 5; round++)
        {
            var appointment = await setup.BookOkAsync(client, At(9, 0).AddDays(round));
            var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => client.SendAsync(
                HttpMethod.Post, $"/appointments/{appointment.Id}/cancel", new { version = appointment.Version }, setup.OwnerToken)));

            responses.Count(response => response.StatusCode == HttpStatusCode.OK).ShouldBe(1);
            foreach (var refused in responses.Where(response => response.StatusCode != HttpStatusCode.OK))
            {
                (await refused.ProblemCodeAsync()).ShouldBeOneOf("Appointment.ConcurrencyConflict", "Appointment.InvalidStatusTransition");
            }
        }
    }
}
