namespace Rendivo.Domain.Common;

/// <summary>What kind of failure an <see cref="Error"/> is. The API maps each kind to an HTTP status.</summary>
public enum ErrorKind
{
    Validation,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict,
    Gone,
    RuleViolation,
    TooManyRequests,

    /// <summary>A service Rendivo depends on, such as the payment provider, couldn't be reached.</summary>
    Unavailable,
}

/// <summary>
/// An expected business failure. <see cref="Code"/> is the stable code from docs/specification.md § 8 that clients
/// act on, and <see cref="Message"/> is the suggested wording to show the user.
/// </summary>
public record Error(string Code, string Message, ErrorKind Kind)
{
    public static Error Unauthorized(string code, string message) => new(code, message, ErrorKind.Unauthorized);

    public static Error Forbidden(string code, string message) => new(code, message, ErrorKind.Forbidden);

    public static Error NotFound(string code, string message) => new(code, message, ErrorKind.NotFound);

    public static Error Conflict(string code, string message) => new(code, message, ErrorKind.Conflict);

    public static Error Gone(string code, string message) => new(code, message, ErrorKind.Gone);

    public static Error RuleViolation(string code, string message) => new(code, message, ErrorKind.RuleViolation);

    public static Error TooManyRequests(string code, string message) => new(code, message, ErrorKind.TooManyRequests);
}
