using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Tenants;
using Rendivo.Infrastructure.Outbox;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Notifications;

[Trait("Feature", "F-051")]
[Trait("Rule", "NTF-002")]
public class ReminderTests(SqlServerFixture sqlServer)
{
    private const string ReminderDue = nameof(AppointmentReminderDue);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private CapturedEmails Emails => sqlServer.Api.Emails;

    [Fact]
    public async Task A_confirmed_appointment_is_reminded_a_day_before_it_starts()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("customer");
        var booked = await setup.BookOkAsync(client, At(9, 0), email);

        var scheduled = (await sqlServer.FindAsync(ReminderDue, booked.Id)).ShouldHaveSingleItem();
        scheduled.NextAttemptAtUtc.ShouldBe(At(9, 0).AddHours(-24));
        await sqlServer.MakeDueAsync(ReminderDue, booked.Id);

        var reminder = await Emails.WaitForAsync(email);
        reminder.ShouldSatisfyAllConditions(
            e => e.Subject.ShouldStartWith($"Reminder: {setup.Service.Name} at Clinic {setup.Slug}"),
            e => e.TextBody.ShouldContain(setup.StaffMember.DisplayName),
            e => e.TextBody.ShouldContain("9:00 AM to 10:00 AM"),
            e => e.TextBody.ShouldContain($"contact Clinic {setup.Slug}"), // An owner's booking has no manage link.
            e => e.HtmlBody.ShouldContain("src=\"cid:logo@rendivo\""));
    }

    [Fact]
    public async Task A_guests_reminder_points_to_the_link_in_their_confirmation()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");
        var verified = await setup.BookAndVerifyAsGuestAsync(client, Emails, At(9, 0), email);
        var sentBefore = Emails.To(email).Count;

        await sqlServer.MakeDueAsync(ReminderDue, verified.Appointment.Id);

        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (Emails.To(email).Count == sentBefore)
        {
            DateTime.UtcNow.ShouldBeLessThan(deadline, "No reminder was sent.");
            await Task.Delay(50, CancellationToken);
        }

        Emails.LastTo(email).TextBody.ShouldContain("use the link in your booking confirmation email");
    }

    [Fact]
    public async Task A_moved_appointment_is_reminded_once_for_its_new_time()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("customer");
        var booked = await setup.BookOkAsync(client, At(9, 0), email);
        var moved = await client.SendAsync(HttpMethod.Post, $"/appointments/{booked.Id}/reschedule", new { startUtc = At(10, 0) }, setup.OwnerToken);
        moved.StatusCode.ShouldBe(HttpStatusCode.OK);

        var due = await sqlServer.MakeDueAsync(ReminderDue, booked.Id);
        due.Count.ShouldBe(2);
        await sqlServer.WaitUntilHandledAsync(due);

        Emails.To(email).ShouldHaveSingleItem().TextBody.ShouldContain("10:00 AM to 11:00 AM");
    }

    [Fact]
    public async Task A_cancelled_appointment_isnt_reminded()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("customer");
        var booked = await setup.BookOkAsync(client, At(9, 0), email);
        (await client.SendAsync(HttpMethod.Post, $"/appointments/{booked.Id}/cancel", token: setup.OwnerToken)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await sqlServer.WaitUntilHandledAsync(await sqlServer.MakeDueAsync(ReminderDue, booked.Id));

        Emails.To(email).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_reminder_due_more_than_once_is_sent_once()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("customer");
        var booked = await setup.BookOkAsync(client, At(9, 0), email);
        var due = new AppointmentReminderDue(booked.Id, setup.Owner.Tenant!.TenantId, At(9, 0), DateTime.UtcNow);
        var dispatcher = sqlServer.Api.Services.GetRequiredService<DomainEventDispatcher>();

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => dispatcher.DispatchAsync(due, new EventActor(null, null), CancellationToken)));
        await dispatcher.DispatchAsync(due, new EventActor(null, null), CancellationToken);

        Emails.To(email).ShouldHaveSingleItem();
        await using var db = sqlServer.CreateDbContext(setup.Owner.Tenant.TenantId);
        (await db.AppointmentReminders.CountAsync(reminder => reminder.AppointmentId == booked.Id, CancellationToken)).ShouldBe(1);
    }

    [Fact]
    public async Task No_reminder_is_scheduled_when_booked_less_than_a_day_ahead()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var booked = await setup.BookOkAsync(client, At(9, 0));
        var dispatcher = sqlServer.Api.Services.GetRequiredService<DomainEventDispatcher>();
        var owner = new EventActor(setup.Owner.User.Id, TenantRole.Owner);
        var scheduledBefore = (await sqlServer.FindAsync(ReminderDue, booked.Id)).Count;

        // As if booked 23 hours, then 25 hours, before it starts.
        await dispatcher.DispatchAsync(Booked(booked.Id, setup, At(9, 0).AddHours(-23)), owner, CancellationToken);
        (await sqlServer.FindAsync(ReminderDue, booked.Id)).Count.ShouldBe(scheduledBefore);
        await dispatcher.DispatchAsync(Booked(booked.Id, setup, At(9, 0).AddHours(-25)), owner, CancellationToken);
        (await sqlServer.FindAsync(ReminderDue, booked.Id)).Count.ShouldBe(scheduledBefore + 1);
    }

    private static AppointmentBooked Booked(Guid appointmentId, BookingSetup setup, DateTime occurredAtUtc) =>
        new(appointmentId, setup.Owner.Tenant!.TenantId, AppointmentStatus.Confirmed, setup.StaffMember.Id, At(9, 0), occurredAtUtc);
}
