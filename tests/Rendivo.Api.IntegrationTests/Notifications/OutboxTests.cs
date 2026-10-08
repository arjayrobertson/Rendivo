using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Notifications;
using Rendivo.Application.Booking;
using Rendivo.Domain.Booking;
using Rendivo.Infrastructure.Database;
using Rendivo.Infrastructure.Outbox;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Notifications;

/// <summary>Emails go through the outbox: saved with the change they report, sent after it, and retried (NTF-003).</summary>
public class OutboxTests(SqlServerFixture sqlServer)
{
    private static readonly BusinessDetails Business = new("Outbox Clinic", "outbox-clinic", "Asia/Manila");

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private CapturedEmails Emails => sqlServer.Api.Emails;

    [Fact]
    [Trait("Rule", "NTF-003")]
    [Trait("Rule", "NTF-005")]
    public async Task An_email_that_fails_is_sent_once_the_mail_server_is_back()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("guest");
        Emails.FailFor(email);

        var pending = await setup.BookAsGuestOkAsync(client, At(9, 0), email);
        Emails.To(email).ShouldBeEmpty();
        Emails.RecoverFor(email);

        var sent = await Emails.WaitForAsync(email);
        var verified = await setup.VerifyAsync(client, pending.Id, CapturedEmails.CodeIn(sent));
        verified.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await verified.ReadAsync<VerifiedAppointmentResponse>()).Appointment.Status.ShouldBe(AppointmentStatus.Confirmed);
    }

    [Fact]
    [Trait("Rule", "NTF-003")]
    public async Task A_waiting_email_is_encrypted_and_its_payload_is_removed_once_it_is_sent()
    {
        sqlServer.SkipIfUnavailable();
        var email = TestApi.UniqueEmail("outbox");
        Emails.FailFor(email);

        var id = await QueueAsync(Code(email, "482915"), sendNow: true);

        var waiting = await FindAsync(id);
        waiting.ShouldSatisfyAllConditions(
            message => message.Status.ShouldBe(OutboxMessageStatus.Pending),
            message => message.Attempts.ShouldBe(1),
            message => message.LastError.ShouldBe("The mail server is unreachable."),
            message => message.Payload.ShouldNotBeNull(),
            message => Contains(message.Payload!, "482915").ShouldBeFalse(),
            message => Contains(message.Payload!, email).ShouldBeFalse());

        Emails.RecoverFor(email);
        (await Emails.WaitForAsync(email)).Subject.ShouldStartWith("482915 ");

        var sent = await WaitUntilProcessedAsync(id);
        sent.ShouldSatisfyAllConditions(
            message => message.Status.ShouldBe(OutboxMessageStatus.Sent),
            message => message.Attempts.ShouldBeGreaterThan(1),
            message => message.Payload.ShouldBeNull(),
            message => message.LastError.ShouldBeNull());
    }

    [Fact]
    [Trait("Rule", "NTF-003")]
    public async Task An_email_saved_but_not_sent_by_its_request_is_sent_in_the_background()
    {
        sqlServer.SkipIfUnavailable();
        var email = TestApi.UniqueEmail("outbox");

        // As if the request stopped after saving, and its lease has ended.
        var id = await QueueAsync(Code(email, "736204"), sendNow: false);
        Emails.To(email).ShouldBeEmpty();
        await EndLeaseAsync(id);

        (await Emails.WaitForAsync(email)).Subject.ShouldStartWith("736204 ");
        (await WaitUntilProcessedAsync(id)).Status.ShouldBe(OutboxMessageStatus.Sent);
    }

    [Fact]
    [Trait("Rule", "NTF-003")]
    public async Task An_email_that_expires_before_it_can_be_sent_is_abandoned()
    {
        sqlServer.SkipIfUnavailable();
        var email = TestApi.UniqueEmail("outbox");
        Emails.FailFor(email);

        // Retries come 0.2, 0.4, and 0.8 seconds apart in the test host, so the code expires first.
        var id = await QueueAsync(Code(email, "105938", expiresAtUtc: DateTime.UtcNow.AddSeconds(1)), sendNow: true);

        var abandoned = await WaitUntilProcessedAsync(id);
        abandoned.ShouldSatisfyAllConditions(
            message => message.Status.ShouldBe(OutboxMessageStatus.Abandoned),
            message => message.Payload.ShouldBeNull(),
            message => message.LastError.ShouldNotBeNull().ShouldContain("expire"));
        Emails.RecoverFor(email);
        Emails.To(email).ShouldBeEmpty();
    }

    [Fact]
    [Trait("Rule", "CON-008")]
    public async Task Simultaneous_senders_send_each_email_once()
    {
        sqlServer.SkipIfUnavailable();
        var emails = Enumerable.Range(0, 30).Select(_ => TestApi.UniqueEmail("outbox")).ToList();
        var ids = new List<Guid>();
        foreach (var email in emails)
        {
            ids.Add(await QueueAsync(Code(email, "264817"), sendNow: false));
        }

        foreach (var id in ids)
        {
            await EndLeaseAsync(id);
        }

        // Four senders at once, besides the test host's own background sender.
        await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            await using var scope = sqlServer.Api.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<OutboxSender>().SendDueAsync(OutboxProcessor.BatchSize, CancellationToken);
        }));

        foreach (var id in ids)
        {
            (await WaitUntilProcessedAsync(id)).Status.ShouldBe(OutboxMessageStatus.Sent);
        }

        foreach (var email in emails)
        {
            Emails.To(email).Count.ShouldBe(1, $"{email} got {Emails.To(email).Count} emails.");
        }
    }

    private static VerificationCodeNotification Code(string email, string code, DateTime? expiresAtUtc = null) =>
        new(email, "Maria Santos", Business, code, expiresAtUtc ?? DateTime.UtcNow.AddMinutes(10), Booking: null);

    private static bool Contains(byte[] payload, string text) =>
        payload.AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0;

    /// <summary>Saves a notification as a request would, and sends it if <paramref name="sendNow"/>.</summary>
    private async Task<Guid> QueueAsync(VerificationCodeNotification notification, bool sendNow)
    {
        await using var scope = sqlServer.Api.Services.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<INotificationOutbox>();
        var db = scope.ServiceProvider.GetRequiredService<RendivoDbContext>();

        outbox.Add(notification);
        var id = db.ChangeTracker.Entries<OutboxMessage>().Single().Entity.Id;
        await db.SaveChangesAsync(CancellationToken);
        if (sendNow)
        {
            await scope.ServiceProvider.GetRequiredService<IOutbox>().SendSavedAsync(CancellationToken);
        }

        return id;
    }

    private async Task EndLeaseAsync(Guid id)
    {
        await using var db = sqlServer.CreateDbContext(tenantId: null);
        await db.OutboxMessages.Where(message => message.Id == id)
            .ExecuteUpdateAsync(message => message.SetProperty(m => m.NextAttemptAtUtc, DateTime.UtcNow.AddSeconds(-1)), CancellationToken);
    }

    private async Task<OutboxMessage> FindAsync(Guid id)
    {
        await using var db = sqlServer.CreateDbContext(tenantId: null);
        return await db.OutboxMessages.AsNoTracking().SingleAsync(message => message.Id == id, CancellationToken);
    }

    private async Task<OutboxMessage> WaitUntilProcessedAsync(Guid id)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var message = await FindAsync(id);
            if (message.Status != OutboxMessageStatus.Pending)
            {
                return message;
            }

            DateTime.UtcNow.ShouldBeLessThan(deadline, $"Outbox message {id} is still pending.");
            await Task.Delay(50, CancellationToken);
        }
    }
}
