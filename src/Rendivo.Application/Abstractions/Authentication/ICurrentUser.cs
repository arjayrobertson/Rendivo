using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Abstractions.Authentication;

/// <summary>The signed-in user making the current request.</summary>
public interface ICurrentUser
{
    /// <summary>The user's ID, or null for an anonymous request.</summary>
    Guid? UserId { get; }

    /// <summary>The user's role in the tenant their token names, or null if it names none.</summary>
    TenantRole? Role { get; }
}
