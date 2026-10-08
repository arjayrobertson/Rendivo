using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Auth;
using Rendivo.Application.Booking;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Tenants;
using Rendivo.Infrastructure.Database;
using Rendivo.Infrastructure.Outbox;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Booking;

[Trait("Feature", "F-027")]
public class AppointmentHistoryTests(SqlServerFixture sqlServer)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private CapturedEmails Emails => sqlServer.Api.Emails;

    [Fact]
    [Trait("Rule", "HIS-001")]
    [Trait("Rule", "HIS-002")]
    public async Task An_owners_changes_are_recorded_with_who_made_them_and_a_refused_change_isnt()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var booked = await setup.BookOkAsync(client, At(9, 0));

        var moved = await client.SendAsync(
            HttpMethod.Post, $"/appointments/{booked.Id}/reschedule", new { startUtc = At(10, 0), version = booked.Version }, setup.OwnerToken);
        moved.StatusCode.ShouldBe(HttpStatusCode.OK);
        var stale = await client.SendAsync(HttpMethod.Post, $"/appointments/{booked.Id}/cancel", new { version = booked.Version }, setup.OwnerToken);
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var cancelled = await client.SendAsync(HttpMethod.Post, $"/appointments/{booked.Id}/cancel", token: setup.OwnerToken);
        cancelled.StatusCode.ShouldBe(HttpStatusCode.OK);

        var history = await HistoryAsync(client, booked.Id, setup.OwnerToken);

        history.Select(entry => entry.Kind).ShouldBe(
            [AppointmentHistoryKind.Booked, AppointmentHistoryKind.Rescheduled, AppointmentHistoryKind.Cancelled]);
        history.ShouldAllBe(entry => entry.ByUserId == setup.Owner.User.Id && entry.ByRole == TenantRole.Owner);
        history[0].ShouldSatisfyAllConditions(
            entry => entry.Status.ShouldBe(AppointmentStatus.Confirmed),
            entry => entry.StartUtc.ShouldBe(At(9, 0)),
            entry => entry.StaffMemberId.ShouldBe(setup.StaffMember.Id));
        history[1].ShouldSatisfyAllConditions(
            entry => entry.StartUtc.ShouldBe(At(10, 0)),
            entry => entry.PreviousStartUtc.ShouldBe(At(9, 0)),
            entry => entry.PreviousStaffMemberId.ShouldBe(setup.StaffMember.Id),
            entry => entry.IsLate.ShouldBeFalse());
        history[2].Status.ShouldBe(AppointmentStatus.Cancelled);
        history.Select(entry => entry.OccurredAtUtc).ShouldBeInOrder();
    }

    [Fact]
    [Trait("Rule", "HIS-001")]
    public async Task A_guests_changes_are_recorded_without_a_user()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var verified = await setup.BookAndVerifyAsGuestAsync(client, Emails, At(9, 0));

        var cancelled = await client.SendAsync(
            HttpMethod.Post, $"/t/{setup.Slug}/appointments/{verified.Appointment.Id}/cancel?token={verified.ManageToken}", new { });
        cancelled.StatusCode.ShouldBe(HttpStatusCode.OK);

        var history = await HistoryAsync(client, verified.Appointment.Id, setup.OwnerToken);
        history.Select(entry => (entry.Kind, entry.Status)).ShouldBe(
        [
            (AppointmentHistoryKind.Booked, AppointmentStatus.Pending),
            (AppointmentHistoryKind.Confirmed, AppointmentStatus.Confirmed),
            (AppointmentHistoryKind.Cancelled, AppointmentStatus.Cancelled),
        ]);
        history.ShouldAllBe(entry => entry.ByUserId == null && entry.ByRole == null);
    }

    [Fact]
    [Trait("Rule", "HIS-001")]
    public async Task A_customers_booking_is_recorded_as_theirs()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var customer = await client.RegisterCustomerOkAsync(setup.Slug);

        var response = await setup.BookAsCustomerAsync(client, customer.AccessToken, At(9, 0));
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var booked = await response.ReadAsync<AppointmentResponse>();

        var entry = (await HistoryAsync(client, booked.Id, setup.OwnerToken)).ShouldHaveSingleItem();
        entry.ShouldSatisfyAllConditions(
            e => e.Kind.ShouldBe(AppointmentHistoryKind.Booked),
            e => e.ByUserId.ShouldBe(customer.User.Id),
            e => e.ByRole.ShouldBe(TenantRole.Customer));
    }

    [Fact]
    [Trait("Rule", "HIS-001")]
    [Trait("Rule", "HIS-003")]
    [Trait("Rule", "AUTH-005")]
    public async Task Staff_see_the_history_of_their_own_appointments_only()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var staff = await SignInAsync(client, setup, setup.StaffMember.Id);
        var (_, otherStaff) = await client.CreateSignedInStaffMemberAsync(setup.Owner);
        var booked = await setup.BookOkAsync(client, At(9, 0));
        await sqlServer.MoveAppointmentAsync(booked.Id, DateTime.UtcNow.AddMinutes(-5));

        var completed = await client.SendAsync(HttpMethod.Post, $"/appointments/{booked.Id}/complete", token: staff.AccessToken);
        completed.StatusCode.ShouldBe(HttpStatusCode.OK);

        var history = await HistoryAsync(client, booked.Id, staff.AccessToken);
        history[^1].ShouldSatisfyAllConditions(
            entry => entry.Kind.ShouldBe(AppointmentHistoryKind.Completed),
            entry => entry.ByUserId.ShouldBe(staff.User.Id),
            entry => entry.ByRole.ShouldBe(TenantRole.Staff));

        var others = await client.SendAsync(HttpMethod.Get, $"/appointments/{booked.Id}/history", token: otherStaff.AccessToken);
        others.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await others.ProblemCodeAsync()).ShouldBe("Appointment.NotFound");
    }

    [Fact]
    [Trait("Rule", "HIS-003")]
    [Trait("Rule", "TEN-005")]
    public async Task Other_businesses_and_anonymous_callers_cant_see_a_history()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var other = await CreateAsync(client);
        var booked = await setup.BookOkAsync(client, At(9, 0));

        var otherOwner = await client.SendAsync(HttpMethod.Get, $"/appointments/{booked.Id}/history", token: other.OwnerToken);
        var anonymous = await client.SendAsync(HttpMethod.Get, $"/appointments/{booked.Id}/history");

        otherOwner.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    [Trait("Rule", "HIS-002")]
    public async Task An_event_delivered_more_than_once_is_recorded_once()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var booked = await setup.BookOkAsync(client, At(9, 0));
        var cancelled = new AppointmentCancelled(
            booked.Id, setup.Owner.Tenant!.TenantId, AppointmentStatus.Cancelled, setup.StaffMember.Id, At(9, 0), DateTime.UtcNow, IsLate: false);
        var dispatcher = sqlServer.Api.Services.GetRequiredService<DomainEventDispatcher>();
        var actor = new EventActor(setup.Owner.User.Id, TenantRole.Owner);

        // Again later, as after a lease ends, and several times at once, as with simultaneous senders.
        await dispatcher.DispatchAsync(cancelled, actor, CancellationToken);
        await dispatcher.DispatchAsync(cancelled, actor, CancellationToken);
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => dispatcher.DispatchAsync(cancelled, actor, CancellationToken)));

        await using var db = sqlServer.CreateDbContext(setup.Owner.Tenant.TenantId);
        (await db.AppointmentHistory.CountAsync(entry => entry.Id == cancelled.Id, CancellationToken)).ShouldBe(1);
        (await HistoryAsync(client, booked.Id, setup.OwnerToken)).Count(entry => entry.Kind == AppointmentHistoryKind.Cancelled).ShouldBe(1);
    }

    [Fact]
    [Trait("Rule", "HIS-002")]
    [Trait("Rule", "NTF-003")]
    public async Task An_event_its_request_didnt_send_is_recorded_in_the_background()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var booked = await setup.BookOkAsync(client, At(9, 0));
        var completed = new AppointmentCompleted(
            booked.Id, setup.Owner.Tenant!.TenantId, AppointmentStatus.Completed, setup.StaffMember.Id, At(9, 0), DateTime.UtcNow);

        // Saved as a request would, which then stops before sending it; its lease ends.
        Guid messageId;
        await using (var scope = sqlServer.Api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RendivoDbContext>();
            var message = scope.ServiceProvider.GetRequiredService<DomainEventOutbox>().ToMessage(completed);
            message.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(-1);
            messageId = message.Id;
            db.OutboxMessages.Add(message);
            await db.SaveChangesAsync(CancellationToken);
        }

        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!(await HistoryAsync(client, booked.Id, setup.OwnerToken)).Any(entry => entry.Kind == AppointmentHistoryKind.Completed))
        {
            DateTime.UtcNow.ShouldBeLessThan(deadline, $"Outbox message {messageId} wasn't handled.");
            await Task.Delay(50, CancellationToken);
        }
    }

    private static async Task<IReadOnlyList<AppointmentHistoryEntryResponse>> HistoryAsync(HttpClient client, Guid appointmentId, string token)
    {
        var response = await client.SendAsync(HttpMethod.Get, $"/appointments/{appointmentId}/history", token: token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return await response.ReadAsync<IReadOnlyList<AppointmentHistoryEntryResponse>>();
    }

    /// <summary>Gives a staff member an account and signs them in.</summary>
    private static async Task<SessionResponse> SignInAsync(HttpClient client, BookingSetup setup, Guid staffMemberId)
    {
        var invitation = await client.InviteAsync(setup.OwnerToken, staffMemberId);
        var accepted = await client.AcceptInvitationAsync(setup.Slug, invitation.Code);
        accepted.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await accepted.ReadAsync<SessionResponse>();
    }
}
