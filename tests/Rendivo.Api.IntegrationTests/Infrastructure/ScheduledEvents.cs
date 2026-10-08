using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rendivo.Infrastructure.Outbox;

namespace Rendivo.Api.IntegrationTests.Infrastructure;

/// <summary>Finds the events scheduled for an appointment in the outbox, and brings them forward.</summary>
internal static class ScheduledEvents
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>The pending outbox messages of event <paramref name="eventName"/> for the appointment.</summary>
    public static async Task<IReadOnlyList<OutboxMessage>> FindAsync(this SqlServerFixture sqlServer, string eventName, Guid appointmentId)
    {
        var protector = sqlServer.Api.Services.GetRequiredService<OutboxPayloadProtector>();
        await using var db = sqlServer.CreateDbContext(tenantId: null);
        var candidates = await db.OutboxMessages.AsNoTracking()
            .Where(message => message.Type == DomainEventOutbox.TypePrefix + eventName && message.Status == OutboxMessageStatus.Pending)
            .ToListAsync(CancellationToken);

        return [.. candidates.Where(message => AppointmentOf(protector, message) == appointmentId)];
    }

    /// <summary>Makes the appointment's scheduled <paramref name="eventName"/> events due now, and returns them.</summary>
    public static async Task<IReadOnlyList<Guid>> MakeDueAsync(this SqlServerFixture sqlServer, string eventName, Guid appointmentId)
    {
        var due = (await sqlServer.FindAsync(eventName, appointmentId)).Select(message => message.Id).ToList();
        due.ShouldNotBeEmpty($"No {eventName} is scheduled for appointment {appointmentId}.");

        await using var db = sqlServer.CreateDbContext(tenantId: null);
        await db.OutboxMessages.Where(message => due.Contains(message.Id))
            .ExecuteUpdateAsync(message => message.SetProperty(m => m.NextAttemptAtUtc, DateTime.UtcNow.AddSeconds(-1)), CancellationToken);
        return due;
    }

    /// <summary>Waits for the background sender to handle the messages.</summary>
    public static async Task WaitUntilHandledAsync(this SqlServerFixture sqlServer, IReadOnlyCollection<Guid> messageIds)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            await using var db = sqlServer.CreateDbContext(tenantId: null);
            var pending = await db.OutboxMessages
                .CountAsync(message => messageIds.Contains(message.Id) && message.Status == OutboxMessageStatus.Pending, CancellationToken);
            if (pending == 0)
            {
                return;
            }

            DateTime.UtcNow.ShouldBeLessThan(deadline, $"{pending} outbox message(s) are still pending.");
            await Task.Delay(50, CancellationToken);
        }
    }

    private static Guid? AppointmentOf(OutboxPayloadProtector protector, OutboxMessage message)
    {
        using var envelope = JsonDocument.Parse(protector.Unprotect(message.Id, message.Payload!));
        return envelope.RootElement.GetProperty("Event").GetProperty("AppointmentId").GetGuid();
    }
}
