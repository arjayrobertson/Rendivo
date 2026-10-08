using Rendivo.Domain.Common;

namespace Rendivo.Application.Abstractions.Messaging;

/// <summary>
/// Schedules a domain event for later, through the outbox: it's saved by the unit of work's next save, and handed to its
/// handlers once <c>dueAtUtc</c> comes, like any other event (decision #79).
/// </summary>
public interface IEventScheduler
{
    /// <param name="expiresAtUtc">When it's no longer worth handling, if it couldn't be handled by then.</param>
    void Schedule(IDomainEvent domainEvent, DateTime dueAtUtc, DateTime expiresAtUtc);
}
