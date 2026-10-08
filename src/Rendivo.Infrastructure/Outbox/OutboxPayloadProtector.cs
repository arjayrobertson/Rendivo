using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace Rendivo.Infrastructure.Outbox;

/// <summary>
/// Encrypts message payloads with AES-256-GCM and the key in <see cref="OutboxOptions.PayloadKey"/>, which isn't in
/// the database, so a copy of the database alone doesn't reveal the codes and manage links waiting to be sent. The
/// message's ID is authenticated with its payload, so a payload can't be moved to another message.
/// </summary>
internal sealed class OutboxPayloadProtector(IOptions<OutboxOptions> options)
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[] _key = Convert.FromBase64String(options.Value.PayloadKey);

    /// <returns>The nonce, the tag, and the ciphertext.</returns>
    public byte[] Protect(Guid messageId, ReadOnlySpan<byte> plaintext)
    {
        var payload = new byte[NonceSize + TagSize + plaintext.Length];
        var nonce = payload.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plaintext, payload.AsSpan(NonceSize + TagSize), payload.AsSpan(NonceSize, TagSize), messageId.ToByteArray());
        return payload;
    }

    /// <exception cref="CryptographicException">The payload was changed, belongs to another message, or was encrypted with another key.</exception>
    public byte[] Unprotect(Guid messageId, byte[] payload)
    {
        if (payload.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("The payload is too short.");
        }

        var plaintext = new byte[payload.Length - NonceSize - TagSize];
        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(
            payload.AsSpan(0, NonceSize), payload.AsSpan(NonceSize + TagSize), payload.AsSpan(NonceSize, TagSize), plaintext, messageId.ToByteArray());
        return plaintext;
    }
}
