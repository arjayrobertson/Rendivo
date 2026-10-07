namespace Rendivo.Application.Abstractions.Authentication;

/// <summary>The signed-in user making the current request.</summary>
public interface ICurrentUser
{
    /// <summary>The user's ID, or null for an anonymous request.</summary>
    Guid? UserId { get; }
}
