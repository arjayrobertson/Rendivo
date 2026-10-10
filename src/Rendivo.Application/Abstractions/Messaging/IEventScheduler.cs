using Rendivo.Domain.Common;

namespace Rendivo.Application.Abstractions.Messaging;

/// <summary>
/// Publishes a domain event that no entity raised, through the outbox: it's saved by the unit of work's next save, and
/// handed to its handlers once it's saved, or when it's due (decision #79).
/// </summary>
public interface IEventScheduler
{
    /// <summary>Handled once it's saved, like an entity's events.</summary>
    void Publish(IDomainEvent domainEvent);

    /// <param name="expiresAtUtc">When it's no longer worth handling, if it couldn't be handled by then.</param>
    void Schedule(IDomainEvent domainEvent, DateTime dueAtUtc, DateTime expiresAtUtc);
}
