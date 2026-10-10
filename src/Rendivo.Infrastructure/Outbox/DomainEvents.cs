using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Telemetry;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Domain.Common;
using Rendivo.Domain.Tenants;
using Rendivo.Infrastructure.Database;

namespace Rendivo.Infrastructure.Outbox;

/// <summary>A domain event as the outbox stores it, with who raised it.</summary>
internal sealed record DomainEventEnvelope(JsonElement Event, Guid? ActorUserId, TenantRole? ActorRole);

/// <summary>
/// Turns the domain events raised by the entities being saved into outbox messages, saved in the same transaction
/// (HIS-002), with the user making the change.
/// </summary>
internal sealed class DomainEventOutbox(OutboxWriter writer, ICurrentUser currentUser, TimeProvider timeProvider)
{
    public const string TypePrefix = "DomainEvent.";

    /// <summary>How long an event is retried, at most.</summary>
    public static readonly TimeSpan RetryLimit = TimeSpan.FromDays(7);

    public OutboxMessage ToMessage(IDomainEvent domainEvent) =>
        ToMessage(domainEvent, dueAtUtc: null, timeProvider.GetUtcNow().UtcDateTime + RetryLimit);

    /// <summary>An event to hand to its handlers at <paramref name="dueAtUtc"/>, or once it's saved without one.</summary>
    public OutboxMessage ToMessage(IDomainEvent domainEvent, DateTime? dueAtUtc, DateTime expiresAtUtc)
    {
        var envelope = new DomainEventEnvelope(
            JsonSerializer.SerializeToElement(domainEvent, domainEvent.GetType()), currentUser.UserId, currentUser.Role);
        return writer.Create(TypePrefix + domainEvent.GetType().Name, envelope, expiresAtUtc, dueAtUtc);
    }
}

/// <summary>Schedules events in the outbox of the scope's database context (decision #79).</summary>
internal sealed class EventScheduler(RendivoDbContext db, DomainEventOutbox domainEvents) : IEventScheduler
{
    public void Publish(IDomainEvent domainEvent) => db.OutboxMessages.Add(domainEvents.ToMessage(domainEvent));

    public void Schedule(IDomainEvent domainEvent, DateTime dueAtUtc, DateTime expiresAtUtc) =>
        db.OutboxMessages.Add(domainEvents.ToMessage(domainEvent, dueAtUtc, expiresAtUtc));
}

/// <summary>
/// Hands a domain event from the outbox to its handlers, in a scope of its own that acts in the event's tenant, then
/// sends what they saved to the outbox. A handler that throws fails the message, which is retried, so every handler
/// sees it again.
/// </summary>
internal sealed class DomainEventDispatcher(IServiceScopeFactory scopeFactory)
{
    private static readonly Dictionary<string, Type> EventTypes = typeof(IDomainEvent).Assembly.GetTypes()
        .Where(type => type is { IsAbstract: false, IsInterface: false } && type.IsAssignableTo(typeof(IDomainEvent)))
        .ToDictionary(type => DomainEventOutbox.TypePrefix + type.Name);

    private static readonly MethodInfo InvokeMethod =
        typeof(DomainEventDispatcher).GetMethod(nameof(InvokeAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly ConcurrentDictionary<Type, Func<object, IDomainEvent, EventActor, CancellationToken, Task>> Invokers = new();

    public static bool Handles(string messageType) => messageType.StartsWith(DomainEventOutbox.TypePrefix, StringComparison.Ordinal);

    /// <exception cref="JsonException">The payload isn't an event of <paramref name="messageType"/>.</exception>
    public async Task DispatchAsync(string messageType, byte[] json, CancellationToken cancellationToken)
    {
        if (!EventTypes.TryGetValue(messageType, out var eventType))
        {
            throw new JsonException($"There's no domain event {messageType}.");
        }

        var envelope = JsonSerializer.Deserialize<DomainEventEnvelope>(json) ?? throw new JsonException("The payload is empty.");
        var domainEvent = (IDomainEvent?)envelope.Event.Deserialize(eventType) ?? throw new JsonException("The event is empty.");
        await DispatchAsync(domainEvent, new EventActor(envelope.ActorUserId, envelope.ActorRole), cancellationToken);
    }

    public async Task DispatchAsync(IDomainEvent domainEvent, EventActor actor, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        if (domainEvent is ITenantOwned owned)
        {
            scope.ServiceProvider.GetRequiredService<ITenantSelector>().Use(owned.TenantId);
            Activity.Current?.SetTag(RendivoTelemetry.Attributes.TenantId, owned.TenantId);
        }

        var eventType = domainEvent.GetType();
        var invoke = Invokers.GetOrAdd(
            eventType,
            static type => InvokeMethod.MakeGenericMethod(type).CreateDelegate<Func<object, IDomainEvent, EventActor, CancellationToken, Task>>());
        foreach (var handler in scope.ServiceProvider.GetServices(typeof(IDomainEventHandler<>).MakeGenericType(eventType)))
        {
            await invoke(handler!, domainEvent, actor, cancellationToken);
        }

        // Such as the events of the changes they made, and their emails.
        await scope.ServiceProvider.GetRequiredService<IOutbox>().SendSavedAsync(cancellationToken);
    }

    private static Task InvokeAsync<TEvent>(object handler, IDomainEvent domainEvent, EventActor actor, CancellationToken cancellationToken)
        where TEvent : IDomainEvent =>
        ((IDomainEventHandler<TEvent>)handler).HandleAsync((TEvent)domainEvent, actor, cancellationToken);
}
