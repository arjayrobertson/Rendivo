using System.Diagnostics.CodeAnalysis;
using System.Net.Mail;

namespace Rendivo.Domain.Users;

/// <summary>An email address in its normalized form: trimmed and lowercased (AUTH-006).</summary>
public sealed record EmailAddress
{
    /// <summary>The longest address SMTP allows (RFC 5321).</summary>
    public const int MaxLength = 254;

    private EmailAddress(string value) => Value = value;

    /// <summary>The normalized address. Two addresses are the same exactly when their values are equal.</summary>
    public string Value { get; }

    public static bool TryCreate(string? email, [NotNullWhen(true)] out EmailAddress? address)
    {
        address = null;
        if (email is null)
        {
            return false;
        }

        var normalized = email.Trim().ToLowerInvariant();
        if (!IsWellFormed(normalized))
        {
            return false;
        }

        address = new EmailAddress(normalized);
        return true;
    }

    /// <exception cref="ArgumentException"><paramref name="email"/> isn't a valid address.</exception>
    public static EmailAddress Create(string email) =>
        TryCreate(email, out var address)
            ? address
            : throw new ArgumentException("Not a valid email address.", nameof(email));

    public override string ToString() => Value;

    // A plain address (no display name) with a dot in the domain. Whether it receives mail is only proven by
    // sending a code to it.
    private static bool IsWellFormed(string email)
    {
        if (email.Length is 0 or > MaxLength || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
        {
            return false;
        }

        var domain = parsed.Host;
        var dot = domain.IndexOf('.', StringComparison.Ordinal);
        return dot > 0 && !domain.EndsWith('.');
    }
}
