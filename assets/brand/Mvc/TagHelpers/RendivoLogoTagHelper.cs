using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Rendivo.Brand.TagHelpers;

/// <summary>
/// Renders the Rendivo logo in MVC views and Razor Pages.
///
/// Usage:
///   &lt;rendivo-logo /&gt;                                 header logo, 40px tall
///   &lt;rendivo-logo variant="Lockup" height="72" /&gt;    with "booked for you."
///   &lt;rendivo-logo variant="Mark" height="32" /&gt;      icon only
///   &lt;rendivo-logo reversed="true" /&gt;                 for teal or dark backgrounds
///
/// Register in Views/_ViewImports.cshtml (or Pages/_ViewImports.cshtml):
///   @addTagHelper *, YourProjectAssemblyName
/// </summary>
[HtmlTargetElement("rendivo-logo", TagStructure = TagStructure.WithoutEndTag)]
public class RendivoLogoTagHelper : TagHelper
{
    private const string BasePath = "/img/brand/";

    public RendivoLogoVariant Variant { get; set; } = RendivoLogoVariant.Logo;
    public bool Reversed { get; set; }
    public int Height { get; set; } = 40;

    [HtmlAttributeName("class")]
    public string? CssClass { get; set; }

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = default!;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        var file = Variant switch
        {
            RendivoLogoVariant.Lockup  => Reversed ? "rendivo-lockup-reversed.svg" : "rendivo-lockup.svg",
            RendivoLogoVariant.Mark    => Reversed ? "rendivo-mark-reversed.svg" : "rendivo-mark.svg",
            RendivoLogoVariant.AppIcon => "rendivo-app-icon.svg",
            _                          => Reversed ? "rendivo-logo-reversed.svg" : "rendivo-logo.svg",
        };

        // Respects apps hosted under a sub-path (for example, /tenant-portal).
        var pathBase = ViewContext.HttpContext.Request.PathBase;

        output.TagName = "img";
        output.TagMode = TagMode.SelfClosing;
        output.Attributes.SetAttribute("src", $"{pathBase}{BasePath}{file}");
        output.Attributes.SetAttribute("alt", Variant == RendivoLogoVariant.Lockup ? "Rendivo, booked for you." : "Rendivo");
        output.Attributes.SetAttribute("height", Height);
        output.Attributes.SetAttribute("style", $"height:{Height}px");
        output.Attributes.SetAttribute("class", string.IsNullOrWhiteSpace(CssClass) ? "rv-logo" : $"rv-logo {CssClass}");
    }
}
