namespace Rendivo.Domain.Common;

/// <summary>Base class for entities: objects with an identity that persists across changes.</summary>
public abstract class Entity
{
    private readonly List<IDomainEvent> _domainEvents = [];

    protected Entity(Guid id) => Id = id;

    /// <summary>For EF Core, which sets <see cref="Id"/> when loading.</summary>
    protected Entity()
    {
    }

    public Guid Id { get; private init; }

    /// <summary>
    /// A new ID. Version 7 GUIDs sort by creation time in .NET; SQL Server orders <c>uniqueidentifier</c>
    /// differently, so large tables choose their clustered index explicitly.
    /// </summary>
    protected static Guid NewId() => Guid.CreateVersion7();

    /// <summary>What happened to this entity since it was last saved. Saving moves them to the outbox.</summary>
    public IReadOnlyList<IDomainEvent> DomainEvents => _domainEvents;

    public void ClearDomainEvents() => _domainEvents.Clear();

    protected void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);
}
