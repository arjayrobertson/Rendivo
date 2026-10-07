using Rendivo.Domain.Common;

namespace Rendivo.Application.Auth;

/// <summary>Authentication error codes from docs/specification.md § 8.</summary>
public static class AuthErrors
{
    /// <summary>Never says whether the email has an account (AUTH-007).</summary>
    public static readonly Error InvalidCredentials = Error.Unauthorized(
        "Auth.InvalidCredentials", "That email and password don't match an account.");

    public static readonly Error Unauthenticated = Error.Unauthorized(
        "Auth.Unauthenticated", "Please sign in to continue.");

    public static readonly Error NotAMember = Error.Forbidden(
        "Auth.NotAMember", "Your account doesn't have access to this business.");

    /// <summary>The role allows the action, but not on this record (AUTH-005).</summary>
    public static readonly Error Forbidden = Error.Forbidden(
        "Auth.Forbidden", "You don't have permission to do that.");

    /// <summary>The token names another business than the one in the URL (AUTH-010).</summary>
    public static readonly Error WrongTenant = Error.Forbidden(
        "Auth.WrongTenant", "You're signed in to another business. Switch to this one to continue.");
}
