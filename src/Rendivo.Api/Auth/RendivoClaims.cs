namespace Rendivo.Api.Auth;

/// <summary>Claims in Rendivo access tokens, besides the standard <c>sub</c> (user ID) and <c>email</c>.</summary>
public static class RendivoClaims
{
    /// <summary>The one tenant the token acts in (AUTH-002). Absent when the token names no tenant.</summary>
    public const string TenantId = "tenant_id";

    /// <summary>The user's role in <see cref="TenantId"/>: Owner, Staff, or Customer.</summary>
    public const string Role = "role";

    /// <summary><c>true</c> for platform admins, whatever tenant the token names.</summary>
    public const string PlatformAdmin = "platform_admin";
}

/// <summary>Authorization policies, applied to endpoint groups.</summary>
public static class Policies
{
    /// <summary>Any signed-in user, whether or not the token names a tenant.</summary>
    public const string SignedIn = nameof(SignedIn);

    /// <summary>An owner of the tenant the token names.</summary>
    public const string TenantOwner = nameof(TenantOwner);

    /// <summary>An owner or staff member of the tenant the token names. Use cases still check which records (AUTH-005).</summary>
    public const string TenantStaff = nameof(TenantStaff);

    /// <summary>A customer of the tenant the token names (AUTH-012).</summary>
    public const string TenantCustomer = nameof(TenantCustomer);

    /// <summary>A Rendivo operator. Grants nothing inside tenants (TEN-005).</summary>
    public const string PlatformAdmin = nameof(PlatformAdmin);
}
