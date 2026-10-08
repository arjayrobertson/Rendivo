namespace Rendivo.Domain.Common;

/// <summary>
/// Something that happened in the domain. Events are saved to the outbox with the change that raised them, and
/// handled after it's committed, at least once: handlers must tolerate seeing an event twice (HIS-002).
/// </summary>
public interface IDomainEvent
{
    /// <summary>Identifies the event, so a handler can tell when it sees it again.</summary>
    Guid Id { get; }

    DateTime OccurredAtUtc { get; }
}
