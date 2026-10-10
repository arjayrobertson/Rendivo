using System.Diagnostics;
using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Abstractions.Telemetry;
using Rendivo.Application.Booking;
using Rendivo.Application.Scheduling;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Scheduling;

/// <summary>Availability is cached, and every change it depends on clears it at once (AVL-008).</summary>
public class AvailabilityCacheTests(SqlServerFixture sqlServer)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Rule", "AVL-008")]
    public async Task A_repeated_request_is_answered_from_the_cache_without_the_database()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var first = ActivityTraceId.CreateRandom();
        var second = ActivityTraceId.CreateRandom();

        var read = await SlotsAsync(CapturedTelemetry.CreateTracedClient(sqlServer.Api, first), setup);
        var cached = await SlotsAsync(CapturedTelemetry.CreateTracedClient(sqlServer.Api, second), setup);

        cached.ShouldBe(read);
        var reading = await UseCaseSpanAsync(first, setup);
        var answering = await UseCaseSpanAsync(second, setup);
        reading.GetTagItem(RendivoTelemetry.Attributes.CacheHit).ShouldBe(false);
        sqlServer.Api.Telemetry.Spans(first).ShouldContain(span => span.ParentSpanId == reading.SpanId && span.Kind == ActivityKind.Client);
        answering.GetTagItem(RendivoTelemetry.Attributes.CacheHit).ShouldBe(true);
        sqlServer.Api.Telemetry.Spans(second).ShouldNotContain(span => span.ParentSpanId == answering.SpanId);
    }

    [Fact]
    [Trait("Rule", "AVL-008")]
    public async Task Booking_cancelling_and_rescheduling_clear_it_at_once()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var other = await setup.AddStaffMemberAsync(client);
        (await SlotsAsync(client, setup)).ShouldContain(At(9, 0));
        (await SlotsAsync(client, setup, other.Id)).ShouldContain(At(10, 0));

        var booked = await setup.BookOkAsync(client, At(9, 0));
        (await SlotsAsync(client, setup)).ShouldNotContain(At(9, 0));

        // Moved to the other staff member: the first is free again, the second isn't.
        var moved = await client.SendAsync(
            HttpMethod.Post, $"/appointments/{booked.Id}/reschedule", new { startUtc = At(10, 0), staffMemberId = other.Id }, setup.OwnerToken);
        moved.StatusCode.ShouldBe(HttpStatusCode.OK, await moved.Content.ReadAsStringAsync(CancellationToken));
        (await SlotsAsync(client, setup)).ShouldContain(At(9, 0));
        (await SlotsAsync(client, setup, other.Id)).ShouldNotContain(At(10, 0));

        var cancelled = await client.SendAsync(HttpMethod.Post, $"/appointments/{booked.Id}/cancel", new { }, setup.OwnerToken);
        cancelled.StatusCode.ShouldBe(HttpStatusCode.OK, await cancelled.Content.ReadAsStringAsync(CancellationToken));
        (await SlotsAsync(client, setup, other.Id)).ShouldContain(At(10, 0));
    }

    [Fact]
    [Trait("Rule", "AVL-008")]
    public async Task A_guest_booking_clears_it_at_once()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        (await SlotsAsync(client, setup)).ShouldContain(At(9, 0));

        await setup.BookAsGuestOkAsync(client, At(9, 0));

        (await SlotsAsync(client, setup)).ShouldNotContain(At(9, 0));
    }

    [Fact]
    [Trait("Rule", "AVL-008")]
    public async Task Changes_to_hours_time_off_the_service_and_settings_clear_it_at_once()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        (await SlotsAsync(client, setup)).ShouldContain(At(9, 0));

        // Working hours: 10:00–12:00 only.
        var hours = await client.SendAsync(HttpMethod.Put, $"/staff/{setup.StaffMember.Id}/working-hours", new
        {
            ranges = Enum.GetValues<DayOfWeek>().Select(day => new { dayOfWeek = day.ToString(), start = "10:00", end = "12:00" }),
        }, setup.OwnerToken);
        hours.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await SlotsAsync(client, setup)).ShouldNotContain(At(9, 0));

        // Time off from 10:00 to 11:00.
        var timeOff = await client.SendAsync(
            HttpMethod.Post, $"/staff/{setup.StaffMember.Id}/time-off", new { startUtc = At(10, 0), endUtc = At(11, 0) }, setup.OwnerToken);
        timeOff.StatusCode.ShouldBe(HttpStatusCode.Created, await timeOff.Content.ReadAsStringAsync(CancellationToken));
        (await SlotsAsync(client, setup)).ShouldNotContain(At(10, 0));

        // Slots every 30 minutes instead of 15.
        var settings = await (await client.SendAsync(HttpMethod.Get, "/tenant/settings", token: setup.OwnerToken))
            .ReadAsync<Application.Tenants.TenantSettingsResponse>();
        (await client.SendAsync(HttpMethod.Put, "/tenant/settings", settings with { SlotIntervalMinutes = 30 }, setup.OwnerToken))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await SlotsAsync(client, setup)).ShouldAllBe(start => start.Minute % 30 == 0);

        // The service, deactivated.
        (await client.SendAsync(HttpMethod.Post, $"/services/{setup.Service.Id}/deactivate", token: setup.OwnerToken))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        var response = await client.GetAsync(new Uri(AvailabilityPath(setup), UriKind.Relative), CancellationToken);
        (await response.ProblemCodeAsync()).ShouldBe("Booking.ServiceNotOffered");
    }

    private static string AvailabilityPath(BookingSetup setup, Guid? staffMemberId = null) =>
        $"/t/{setup.Slug}/availability?serviceId={setup.Service.Id}&staffMemberId={staffMemberId ?? setup.StaffMember.Id}&date={Day:yyyy-MM-dd}";

    private static async Task<DateTime[]> SlotsAsync(HttpClient client, BookingSetup setup, Guid? staffMemberId = null)
    {
        var response = await client.GetAsync(new Uri(AvailabilityPath(setup, staffMemberId), UriKind.Relative), CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return [.. (await response.ReadAsync<AvailabilityResponse>()).Slots.Select(slot => slot.StartUtc)];
    }

    private async Task<Activity> UseCaseSpanAsync(ActivityTraceId traceId, BookingSetup setup)
    {
        await sqlServer.Api.Telemetry.WaitForRequestSpanAsync(traceId, "GET", $"/t/{setup.Slug}/availability");
        return sqlServer.Api.Telemetry.Spans(traceId).Single(span => span.DisplayName == "GetAvailability");
    }
}
