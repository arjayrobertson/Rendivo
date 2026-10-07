using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Tenants;

internal static class TenantValidationMessages
{
    public static readonly string Slug =
        $"Use {Domain.Tenants.Slug.MinLength} to {Domain.Tenants.Slug.MaxLength} lowercase letters, digits, and single hyphens, "
        + "starting and ending with a letter or digit.";

    public const string TimeZone = "Use an IANA time zone ID, such as Asia/Manila.";

    public static readonly string Name = $"Use at most {Tenant.NameMaxLength} characters.";
}
