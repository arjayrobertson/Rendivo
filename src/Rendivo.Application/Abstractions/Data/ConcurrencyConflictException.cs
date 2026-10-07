namespace Rendivo.Application.Abstractions.Data;

/// <summary>
/// A save found that a record it changed had been changed by another request since it was read, for example a
/// one-time code used twice at once. The API returns it as a <c>Conflict</c> unless the use case handles it.
/// </summary>
public sealed class ConcurrencyConflictException(string message, Exception innerException)
    : Exception(message, innerException);
