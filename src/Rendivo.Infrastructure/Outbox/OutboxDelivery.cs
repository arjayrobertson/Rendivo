using Microsoft.Extensions.Logging;
using Rendivo.Application.Abstractions.Messaging;

namespace Rendivo.Infrastructure.Outbox;

/// <summary>Sends the outbox messages a scope saved, when its command finishes (NTF-003).</summary>
internal sealed partial class OutboxDelivery(OutboxWriter writer, OutboxSender sender, ILogger<OutboxDelivery> logger) : IOutbox
{
    public async Task SendSavedAsync(CancellationToken cancellationToken)
    {
        var created = writer.TakeCreated();
        if (created.Length == 0)
        {
            return;
        }

        try
        {
            await sender.SendAsync(created, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The change is saved, so the request succeeds (NTF-005); the background sender takes the messages when
            // their lease ends.
            LogNotSent(exception, created.Length);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Couldn't send {Count} saved outbox message(s); the background sender will")]
    private partial void LogNotSent(Exception exception, int count);
}
