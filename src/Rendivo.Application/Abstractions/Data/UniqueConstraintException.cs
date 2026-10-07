namespace Rendivo.Application.Abstractions.Data;

/// <summary>
/// A save broke a uniqueness rule that a check just before it saw as satisfied, because another request changed
/// the data in between. The API returns it as a <c>Conflict</c>; retrying then reports the specific error.
/// </summary>
public sealed class UniqueConstraintException(string message, Exception innerException)
    : Exception(message, innerException);
