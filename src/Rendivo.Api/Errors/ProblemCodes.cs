namespace Rendivo.Api.Errors;

/// <summary>
/// Every error response is Problem Details with a <c>code</c> extension that clients act on (docs/specification.md § 8).
/// Business errors carry their own code; other errors get a general code for their status.
/// </summary>
internal static class ProblemCodes
{
    public const string ExtensionKey = "code";

    public const string Conflict = "Conflict";

    public static string ForStatus(int statusCode) => statusCode switch
    {
        StatusCodes.Status400BadRequest => "BadRequest",
        StatusCodes.Status401Unauthorized => "Auth.Unauthenticated",
        StatusCodes.Status403Forbidden => "Auth.Forbidden",
        StatusCodes.Status404NotFound => "NotFound",
        StatusCodes.Status405MethodNotAllowed => "MethodNotAllowed",
        StatusCodes.Status409Conflict => Conflict,
        StatusCodes.Status415UnsupportedMediaType => "UnsupportedMediaType",
        StatusCodes.Status429TooManyRequests => "RateLimited",
        >= StatusCodes.Status500InternalServerError => "ServerError",
        _ => "Error",
    };
}
