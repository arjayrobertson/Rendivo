using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Rendivo.Domain.Tenants;

/// <summary>
/// A tenant's short public name, used in URLs such as <c>/t/smile-dental</c> (TEN-002): 3 to 50 lowercase letters,
/// digits, and single hyphens, starting and ending with a letter or digit.
/// </summary>
public sealed record Slug
{
    public const int MinLength = 3;
    public const int MaxLength = 50;

    private Slug(string value) => Value = value;

    public string Value { get; }

    /// <summary>Accepts any letter case and surrounding spaces, so <c>Smile-Dental</c> becomes <c>smile-dental</c>.</summary>
    public static bool TryCreate(string? value, [NotNullWhen(true)] out Slug? slug)
    {
        slug = null;
        if (value is null)
        {
            return false;
        }

        var normalized = value.Trim().ToLowerInvariant();
        if (!IsValid(normalized))
        {
            return false;
        }

        slug = new Slug(normalized);
        return true;
    }

    /// <exception cref="ArgumentException"><paramref name="value"/> isn't a valid slug.</exception>
    public static Slug Create(string value) =>
        TryCreate(value, out var slug)
            ? slug
            : throw new ArgumentException("Not a valid slug.", nameof(value));

    /// <summary>
    /// Makes a slug from a business name, for example <c>Café Niño's Salon</c> becomes <c>cafe-ninos-salon</c>.
    /// Returns null if the name has fewer than <see cref="MinLength"/> letters and digits to build one from.
    /// </summary>
    public static Slug? FromName(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var character in name.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark
                || character is '\'' or '’')
            {
                continue; // Drop accents and apostrophes: "Niño's" → "Ninos".
            }

            var lower = char.ToLowerInvariant(character);
            if (char.IsAsciiLetterOrDigit(lower))
            {
                builder.Append(lower);
            }
            else if (builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        var slug = builder.ToString().Trim('-');
        if (slug.Length > MaxLength)
        {
            slug = slug[..MaxLength].TrimEnd('-');
        }

        return TryCreate(slug, out var result) ? result : null;
    }

    public override string ToString() => Value;

    private static bool IsValid(string value)
    {
        if (value.Length is < MinLength or > MaxLength || value[0] == '-' || value[^1] == '-')
        {
            return false;
        }

        for (var i = 0; i < value.Length; i++)
        {
            var character = value[i];
            var allowed = char.IsAsciiLetterLower(character)
                || char.IsAsciiDigit(character)
                || (character == '-' && value[i - 1] != '-');
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }
}
