using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Booking;
using Rendivo.Domain.Booking;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Booking;

[Trait("Feature", "F-044")]
public class PendingExpiryTests(SqlServerFixture sqlServer)
{
    private const string ExpiryDue = nameof(PendingAppointmentExpiryDue);

    private CapturedEmails Emails => sqlServer.Api.Emails;

    [Fact]
    [Trait("Rule", "STS-006")]
    [Trait("Rule", "GST-009")]
    [Trait("Rule", "HIS-001")]
    public async Task A_pending_booking_not_confirmed_in_time_becomes_expired()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");
        var pending = await setup.BookAsGuestOkAsync(client, At(9, 0), email);
        var scheduled = (await sqlServer.FindAsync(ExpiryDue, pending.Id)).ShouldHaveSingleItem();
        scheduled.NextAttemptAtUtc.ShouldBe(pending.PendingExpiresAtUtc!.Value);

        await sqlServer.ExpirePendingAsync(pending.Id);
        await sqlServer.WaitUntilHandledAsync(await sqlServer.MakeDueAsync(ExpiryDue, pending.Id));

        var appointment = await (await client.SendAsync(HttpMethod.Get, $"/appointments/{pending.Id}", token: setup.OwnerToken)).ReadAsync<AppointmentResponse>();
        appointment.Status.ShouldBe(AppointmentStatus.Expired);
        appointment.PendingExpiresAtUtc.ShouldBeNull();

        var history = await (await client.SendAsync(HttpMethod.Get, $"/appointments/{pending.Id}/history", token: setup.OwnerToken))
            .ReadAsync<IReadOnlyList<AppointmentHistoryEntryResponse>>();
        history[^1].ShouldSatisfyAllConditions(
            entry => entry.Kind.ShouldBe(AppointmentHistoryKind.Expired),
            entry => entry.ByUserId.ShouldBeNull(),
            entry => entry.ByRole.ShouldBeNull());

        var verify = await setup.VerifyAsync(client, pending.Id, Emails.LastCodeTo(email));
        verify.StatusCode.ShouldBe(HttpStatusCode.Gone);
        (await verify.ProblemCodeAsync()).ShouldBe("Booking.PendingExpired");
        var cancel = await client.SendAsync(HttpMethod.Post, $"/appointments/{pending.Id}/cancel", token: setup.OwnerToken);
        cancel.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await cancel.ProblemCodeAsync()).ShouldBe("Appointment.InvalidStatusTransition");
    }

    [Fact]
    [Trait("Rule", "STS-006")]
    public async Task A_booking_confirmed_in_time_doesnt_expire()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var verified = await setup.BookAndVerifyAsGuestAsync(client, Emails, At(9, 0));

        await sqlServer.WaitUntilHandledAsync(await sqlServer.MakeDueAsync(ExpiryDue, verified.Appointment.Id));

        var appointment = await (await client.SendAsync(HttpMethod.Get, $"/appointments/{verified.Appointment.Id}", token: setup.OwnerToken))
            .ReadAsync<AppointmentResponse>();
        appointment.Status.ShouldBe(AppointmentStatus.Confirmed);
    }
}
