namespace Rendivo.Brand;

/// <summary>Logo layouts available in the Rendivo brand kit.</summary>
public enum RendivoLogoVariant
{
    /// <summary>Mark + wordmark. Default for app headers and navigation.</summary>
    Logo,

    /// <summary>Mark + wordmark + "booked for you." For landing pages, login, and splash screens.</summary>
    Lockup,

    /// <summary>Calendar mark only. For tight spaces and loading states.</summary>
    Mark,

    /// <summary>Full-tile app icon. For install prompts and profile images.</summary>
    AppIcon
}
