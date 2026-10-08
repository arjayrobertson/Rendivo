namespace Rendivo.Application.Abstractions.Messaging;

/// <summary>
/// Messages saved with a change, sent once it's committed (NTF-003): notifications, and the domain events of the
/// entities saved.
/// </summary>
public interface IOutbox
{
    /// <summary>
    /// Sends the messages saved in this scope, without waiting for the background sender. The dispatcher calls it after
    /// each command; what can't be sent now is retried in the background.
    /// </summary>
    Task SendSavedAsync(CancellationToken cancellationToken);
}
