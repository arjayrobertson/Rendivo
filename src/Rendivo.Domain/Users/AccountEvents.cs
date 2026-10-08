using Rendivo.Domain.Common;

namespace Rendivo.Domain.Users;

/// <summary>An account's email was verified, for the first time (AUTH-013).</summary>
public sealed record AccountEmailVerified(Guid UserId, DateTime OccurredAtUtc) : IDomainEvent
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
}
