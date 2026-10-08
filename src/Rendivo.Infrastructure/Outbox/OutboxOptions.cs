namespace Rendivo.Infrastructure.Outbox;

/// <summary>The <c>Outbox</c> configuration section.</summary>
public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    /// <summary>AES-256 needs a 256-bit key.</summary>
    public const int PayloadKeyBytes = 32;

    /// <summary>
    /// The base64 key that encrypts message payloads, which hold codes and manage links. Development has one in
    /// appsettings.Development.json; every other environment must set it, for example with the
    /// <c>Outbox__PayloadKey</c> environment variable. Messages saved with another key can't be sent.
    /// </summary>
    public string PayloadKey { get; set; } = string.Empty;

    /// <summary>How often the background sender looks for messages that are due.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>The wait after a message's first failed send. It doubles with each failure, up to 15 minutes.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(10);

    internal bool HasValidPayloadKey()
    {
        var key = new byte[PayloadKeyBytes];
        return Convert.TryFromBase64String(PayloadKey, key, out var length) && length == PayloadKeyBytes;
    }
}
