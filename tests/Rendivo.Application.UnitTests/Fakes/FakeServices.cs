using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.UnitTests.Fakes;

/// <summary>"Hashes" by prefixing, and records every hash it was asked to verify against.</summary>
internal sealed class FakePasswordHasher : IPasswordHasher
{
    public List<string?> VerifiedHashes { get; } = [];

    public bool ReportRehashNeeded { get; set; }

    public static string HashOf(string password) => "hashed:" + password;

    public string Hash(string password) => HashOf(password);

    public PasswordVerification Verify(string? passwordHash, string password)
    {
        VerifiedHashes.Add(passwordHash);

        if (passwordHash != HashOf(password))
        {
            return PasswordVerification.Failed;
        }

        return ReportRehashNeeded ? PasswordVerification.SucceededRehashNeeded : PasswordVerification.Succeeded;
    }
}

internal sealed class FakeAccessTokenIssuer : IAccessTokenIssuer
{
    public static readonly DateTime ExpiresAtUtc = new(2026, 10, 7, 2, 0, 0, DateTimeKind.Utc);

    public AccessTokenSubject? LastSubject { get; private set; }

    public AccessToken Issue(AccessTokenSubject subject)
    {
        LastSubject = subject;
        return new AccessToken($"token-for-{subject.UserId}-in-{subject.TenantId}", ExpiresAtUtc);
    }
}

internal sealed class FakeCurrentUser(Guid? userId, TenantRole? role = null) : ICurrentUser
{
    public Guid? UserId => userId;

    public TenantRole? Role => role;
}

internal sealed class FakeTenantContext(Guid? tenantId) : ITenantContext
{
    public Guid? TenantId => tenantId;
}

internal sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => utcNow;
}
