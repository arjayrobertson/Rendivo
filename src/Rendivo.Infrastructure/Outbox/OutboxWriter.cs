using System.Text.Json;

namespace Rendivo.Infrastructure.Outbox;

/// <summary>
/// Creates the outbox messages of one scope, and remembers them so the scope can send the ones that were saved
/// (<see cref="OutboxDelivery"/>).
/// </summary>
internal sealed class OutboxWriter(OutboxPayloadProtector protector, TimeProvider timeProvider)
{
    private readonly List<Guid> _created = [];

    /// <summary>A message for <paramref name="payload"/>, to add to the database context with the change it belongs to.</summary>
    public OutboxMessage Create<TPayload>(string type, TPayload payload, DateTime expiresAtUtc)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var id = Guid.CreateVersion7();
        _created.Add(id);

        return new OutboxMessage
        {
            Id = id,
            Type = type,
            Payload = protector.Protect(id, JsonSerializer.SerializeToUtf8Bytes(payload)),
            CreatedAtUtc = nowUtc,

            // This scope sends it once it's saved; the background sender takes it only if that doesn't happen.
            NextAttemptAtUtc = nowUtc + OutboxSender.Lease,
            ExpiresAtUtc = expiresAtUtc,
            Status = OutboxMessageStatus.Pending,
        };
    }

    /// <summary>The messages created since the last call. Those that weren't saved, or were rolled back, aren't in the database.</summary>
    public Guid[] TakeCreated()
    {
        Guid[] created = [.. _created];
        _created.Clear();
        return created;
    }
}
