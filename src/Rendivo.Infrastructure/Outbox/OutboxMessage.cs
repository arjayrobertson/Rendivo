namespace Rendivo.Infrastructure.Outbox;

/// <summary>
/// A message saved in the same transaction as the change it reports, and sent once that change is committed
/// (NTF-003). It isn't tenant-owned: the background sender works for every business.
/// </summary>
public sealed class OutboxMessage
{
    public const int TypeMaxLength = 100;

    public const int LastErrorMaxLength = 2000;

    public Guid Id { get; init; }

    /// <summary>What the payload is, such as <see cref="NotificationOutbox.VerificationCodeType"/>.</summary>
    public required string Type { get; init; }

    /// <summary>Encrypted (<see cref="OutboxPayloadProtector"/>), and removed once the message is sent or abandoned.</summary>
    public byte[]? Payload { get; set; }

    public DateTime CreatedAtUtc { get; init; }

    /// <summary>
    /// When the message is next due. A sender that takes it first moves this to the end of a lease, so no other
    /// sender takes it meanwhile (CON-008).
    /// </summary>
    public DateTime NextAttemptAtUtc { get; set; }

    /// <summary>When the message is no longer worth sending, such as when the code in it expires.</summary>
    public DateTime ExpiresAtUtc { get; init; }

    /// <summary>How many times sending it was tried.</summary>
    public int Attempts { get; set; }

    /// <summary>Why the last attempt failed.</summary>
    public string? LastError { get; set; }

    public OutboxMessageStatus Status { get; set; }

    /// <summary>When it was sent or abandoned.</summary>
    public DateTime? ProcessedAtUtc { get; set; }
}

public enum OutboxMessageStatus
{
    /// <summary>Not sent yet; it's sent when it's due.</summary>
    Pending,

    Sent,

    /// <summary>Given up on: it expired before it could be sent, or it can't be read.</summary>
    Abandoned,
}
