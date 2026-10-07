using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Booking;
using Rendivo.Application.Staff;
using Rendivo.Domain.Booking;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Booking;

public class AppointmentLifecycleTests(SqlServerFixture sqlServer)
{
    [Fact]
    [Trait("Rule", "BKG-010")]
    [Trait("Feature", "F-043")]
    public async Task A_cancellation_inside_the_deadline_is_flagged_late()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var early = await setup.BookOkAsync(client, At(9, 0));
        var late = await setup.BookOkAsync(client, At(10, 15));
        await sqlServer.MoveAppointmentAsync(late.Id, DateTime.UtcNow.AddHours(3)); // Inside the 24-hour deadline.

        var earlyCancelled = await ChangeAsync(client, setup.OwnerToken, early.Id, "cancel");
        var lateCancelled = await ChangeAsync(client, setup.OwnerToken, late.Id, "cancel");

        earlyCancelled.ShouldSatisfyAllConditions(
            a => a.Status.ShouldBe(AppointmentStatus.Cancelled),
            a => a.IsLateCancellation.ShouldBeFalse(),
            a => a.CancelledAtUtc.ShouldNotBeNull());
        lateCancelled.IsLateCancellation.ShouldBeTrue();
    }

    [Fact]
    [Trait("Rule", "STS-001")]
    [Trait("Rule", "STS-002")]
    public async Task Cancelled_completed_and_no_show_are_final()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var appointment = await setup.BookOkAsync(client, At(9, 0));
        await ChangeAsync(client, setup.OwnerToken, appointment.Id, "cancel");

        foreach (var change in new[] { "cancel", "complete", "no-show" })
        {
            var response = await client.SendAsync(HttpMethod.Post, $"/appointments/{appointment.Id}/{change}", token: setup.OwnerToken);
            response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await response.ProblemCodeAsync()).ShouldBe("Appointment.InvalidStatusTransition");
        }

        var move = await client.SendAsync(HttpMethod.Post, $"/appointments/{appointment.Id}/reschedule", new { startUtc = At(10, 15) }, setup.OwnerToken);
        (await move.ProblemCodeAsync()).ShouldBe("Appointment.InvalidStatusTransition");
    }

    [Fact]
    [Trait("Rule", "STS-003")]
    [Trait("Feature", "F-032")]
    public async Task Completed_and_no_show_are_set_once_the_appointment_has_started()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var (staffMember, staff) = await client.CreateSignedInStaffMemberAsync(setup.Owner);
        await client.SendAsync(HttpMethod.Put, $"/staff/{staffMember.Id}/services", new { serviceIds = new[] { setup.Service.Id } }, setup.OwnerToken);
        await client.SendAsync(HttpMethod.Put, $"/staff/{staffMember.Id}/working-hours", new
        {
            ranges = new[] { new { dayOfWeek = Day.DayOfWeek.ToString(), start = "09:00", end = "12:00" } },
        }, setup.OwnerToken);
        var mine = await (await setup.BookAsync(client, At(9, 0), staffMemberId: staffMember.Id)).ReadAsync<AppointmentResponse>();
        var colleagues = await setup.BookOkAsync(client, At(9, 0));

        var tooEarly = await client.SendAsync(HttpMethod.Post, $"/appointments/{mine.Id}/complete", token: staff.AccessToken);
        await sqlServer.MoveAppointmentAsync(mine.Id, DateTime.UtcNow.AddMinutes(-30));
        await sqlServer.MoveAppointmentAsync(colleagues.Id, DateTime.UtcNow.AddMinutes(-30));
        var completed = await ChangeAsync(client, staff.AccessToken, mine.Id, "complete");
        var notMine = await client.SendAsync(HttpMethod.Post, $"/appointments/{colleagues.Id}/no-show", token: staff.AccessToken);
        var noShow = await ChangeAsync(client, setup.OwnerToken, colleagues.Id, "no-show");

        (await tooEarly.ProblemCodeAsync()).ShouldBe("Appointment.InvalidStatusTransition");
        completed.Status.ShouldBe(AppointmentStatus.Completed);
        notMine.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        noShow.Status.ShouldBe(AppointmentStatus.NoShow);
    }

    [Fact]
    [Trait("Rule", "BKG-011")]
    [Trait("Rule", "BKG-012")]
    [Trait("Feature", "F-042")]
    public async Task Rescheduling_moves_the_same_appointment_and_ignores_its_old_time()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var appointment = await setup.BookOkAsync(client, At(9, 0));

        // 09:15 overlaps the old 09:00 booking; the appointment doesn't block itself.
        var moved = await client.SendAsync(
            HttpMethod.Post, $"/appointments/{appointment.Id}/reschedule", new { startUtc = At(9, 15), version = appointment.Version }, setup.OwnerToken);

        moved.StatusCode.ShouldBe(HttpStatusCode.OK, await moved.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var result = await moved.ReadAsync<AppointmentResponse>();
        result.ShouldSatisfyAllConditions(
            a => a.Id.ShouldBe(appointment.Id),
            a => a.StartUtc.ShouldBe(At(9, 15)),
            a => a.EndUtc.ShouldBe(At(10, 15)),
            a => a.BlockedUntilUtc.ShouldBe(At(10, 30)),
            a => a.PriceAtBooking.ShouldBe(appointment.PriceAtBooking),
            a => a.Customer.ShouldBe(appointment.Customer),
            a => a.IsLateReschedule.ShouldBeFalse(),
            a => a.Version.ShouldNotBe(appointment.Version));
    }

    [Fact]
    [Trait("Rule", "BKG-012")]
    public async Task A_new_time_must_pass_every_booking_rule()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var first = await setup.BookOkAsync(client, At(9, 0));
        var second = await setup.BookOkAsync(client, At(10, 15));
        var stranger = await client.CreateStaffMemberAsync(setup.OwnerToken);
        var path = $"/appointments/{second.Id}/reschedule";

        var taken = await client.SendAsync(HttpMethod.Post, path, new { startUtc = At(9, 30) }, setup.OwnerToken);
        var closed = await client.SendAsync(HttpMethod.Post, path, new { startUtc = At(14, 0) }, setup.OwnerToken);
        var notOffered = await client.SendAsync(HttpMethod.Post, path, new { startUtc = At(10, 15), staffMemberId = stranger.Id }, setup.OwnerToken);

        (await taken.ProblemCodeAsync()).ShouldBe("Booking.SlotUnavailable");
        (await closed.ProblemCodeAsync()).ShouldBe("Booking.OutsideWorkingHours");
        (await notOffered.ProblemCodeAsync()).ShouldBe("Booking.ServiceNotOffered");
        first.Status.ShouldBe(AppointmentStatus.Confirmed);
    }

    [Fact]
    [Trait("Rule", "BKG-013")]
    public async Task Rescheduling_inside_the_cancellation_deadline_is_flagged_late()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var appointment = await setup.BookOkAsync(client, At(9, 0));
        await sqlServer.MoveAppointmentAsync(appointment.Id, DateTime.UtcNow.AddHours(3));

        var moved = await client.SendAsync(HttpMethod.Post, $"/appointments/{appointment.Id}/reschedule", new { startUtc = At(10, 15) }, setup.OwnerToken);

        (await moved.ReadAsync<AppointmentResponse>()).IsLateReschedule.ShouldBeTrue();
    }

    [Fact]
    [Trait("Rule", "STS-004")]
    public async Task A_change_based_on_an_outdated_copy_fails()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var appointment = await setup.BookOkAsync(client, At(9, 0));
        await client.SendAsync(HttpMethod.Post, $"/appointments/{appointment.Id}/reschedule", new { startUtc = At(10, 15) }, setup.OwnerToken);

        var stale = await client.SendAsync(
            HttpMethod.Post, $"/appointments/{appointment.Id}/cancel", new { version = appointment.Version }, setup.OwnerToken);

        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await stale.ProblemCodeAsync()).ShouldBe("Appointment.ConcurrencyConflict");
    }

    [Fact]
    [Trait("Feature", "F-024")]
    [Trait("Feature", "F-031")]
    public async Task Owners_see_every_appointment_and_staff_their_own()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var (staffMember, staff) = await client.CreateSignedInStaffMemberAsync(setup.Owner);
        await client.SendAsync(HttpMethod.Put, $"/staff/{staffMember.Id}/services", new { serviceIds = new[] { setup.Service.Id } }, setup.OwnerToken);
        await client.SendAsync(HttpMethod.Put, $"/staff/{staffMember.Id}/working-hours", new
        {
            ranges = new[] { new { dayOfWeek = Day.DayOfWeek.ToString(), start = "09:00", end = "12:00" } },
        }, setup.OwnerToken);
        var theirs = await setup.BookOkAsync(client, At(9, 0));
        var mine = await (await setup.BookAsync(client, At(9, 0), staffMemberId: staffMember.Id)).ReadAsync<AppointmentResponse>();
        var period = $"fromUtc={At(0, 0):yyyy-MM-ddTHH:mm:ssZ}&toUtc={At(23, 59):yyyy-MM-ddTHH:mm:ssZ}";

        var ownersView = await (await client.SendAsync(HttpMethod.Get, $"/appointments?{period}", token: setup.OwnerToken)).ReadAsync<List<AppointmentResponse>>();
        var staffView = await (await client.SendAsync(HttpMethod.Get, $"/appointments?{period}", token: staff.AccessToken)).ReadAsync<List<AppointmentResponse>>();
        var othersList = await client.SendAsync(HttpMethod.Get, $"/appointments?{period}&staffMemberId={setup.StaffMember.Id}", token: staff.AccessToken);
        var othersOne = await client.SendAsync(HttpMethod.Get, $"/appointments/{theirs.Id}", token: staff.AccessToken);

        ownersView.Select(a => a.Id).ShouldBe([theirs.Id, mine.Id], ignoreOrder: true);
        staffView.Select(a => a.Id).ShouldBe([mine.Id]);
        othersList.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        othersOne.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    [Trait("Rule", "SVC-008")]
    public async Task Staff_and_services_with_upcoming_appointments_cant_be_deactivated()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var appointment = await setup.BookOkAsync(client, At(9, 0));

        var staffRefused = await client.SendAsync(HttpMethod.Post, $"/staff/{setup.StaffMember.Id}/deactivate", token: setup.OwnerToken);
        var serviceRefused = await client.SendAsync(HttpMethod.Post, $"/services/{setup.Service.Id}/deactivate", token: setup.OwnerToken);
        await ChangeAsync(client, setup.OwnerToken, appointment.Id, "cancel");
        var staffAllowed = await client.SendAsync(HttpMethod.Post, $"/staff/{setup.StaffMember.Id}/deactivate", token: setup.OwnerToken);

        (await staffRefused.ProblemCodeAsync()).ShouldBe("Staff.HasUpcomingAppointments");
        (await serviceRefused.ProblemCodeAsync()).ShouldBe("Service.HasUpcomingAppointments");
        staffAllowed.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    [Trait("Rule", "SCH-005")]
    public async Task Time_off_over_an_appointment_lists_it_and_keeps_it()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var appointment = await setup.BookOkAsync(client, At(9, 0));

        var added = await (await client.SendAsync(
            HttpMethod.Post, $"/staff/{setup.StaffMember.Id}/time-off", new { startUtc = At(0, 0), endUtc = At(23, 0) }, setup.OwnerToken))
            .ReadAsync<AddedTimeOffResponse>();
        var reread = await (await client.SendAsync(HttpMethod.Get, $"/appointments/{appointment.Id}", token: setup.OwnerToken)).ReadAsync<AppointmentResponse>();

        added.OverlappingAppointments.ShouldHaveSingleItem().Id.ShouldBe(appointment.Id);
        reread.Status.ShouldBe(AppointmentStatus.Confirmed);
    }

    private static async Task<AppointmentResponse> ChangeAsync(HttpClient client, string token, Guid appointmentId, string change)
    {
        var response = await client.SendAsync(HttpMethod.Post, $"/appointments/{appointmentId}/{change}", token: token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return await response.ReadAsync<AppointmentResponse>();
    }
}
