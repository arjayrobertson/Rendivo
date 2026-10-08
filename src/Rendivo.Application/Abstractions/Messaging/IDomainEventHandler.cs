using Rendivo.Domain.Common;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Abstractions.Messaging;

/// <summary>Who raised a domain event: the signed-in user and their role, or neither, such as a guest with a code or link.</summary>
public sealed record EventActor(Guid? UserId, TenantRole? Role);

/// <summary>
/// Handles a domain event after the change that raised it is committed, through the outbox. It runs acting in the
/// event's tenant, and may see an event more than once, so it must tolerate that (HIS-002).
/// </summary>
public interface IDomainEventHandler<in TEvent>
    where TEvent : IDomainEvent
{
    Task HandleAsync(TEvent domainEvent, EventActor actor, CancellationToken cancellationToken);
}
