using Rendivo.Domain.Common;

namespace Rendivo.Domain.Staff;

/// <summary>
/// An owner's invitation for a staff member to sign in (AUTH-011). Only a hash of its one-time code is stored;
/// the code itself is shown once, to the owner who creates it.
/// </summary>
public sealed class StaffInvitation : Entity, ITenantOwned
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private StaffInvitation(Guid id, Guid tenantId, Guid staffMemberId, string codeHash, DateTime createdAtUtc)
        : base(id)
    {
        TenantId = tenantId;
        StaffMemberId = staffMemberId;
        CodeHash = codeHash;
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = createdAtUtc + Lifetime;
    }

    // For EF Core.
    private StaffInvitation()
    {
        CodeHash = null!;
    }

    public Guid TenantId { get; private set; }

    public Guid StaffMemberId { get; private set; }

    public string CodeHash { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime ExpiresAtUtc { get; private set; }

    /// <summary>When the invitation was used, or null if it hasn't been. A code works once.</summary>
    public DateTime? AcceptedAtUtc { get; private set; }

    public static StaffInvitation Create(Guid tenantId, Guid staffMemberId, string codeHash, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrEmpty(codeHash);

        return new StaffInvitation(NewId(), tenantId, staffMemberId, codeHash, nowUtc);
    }

    public bool CanBeAcceptedAt(DateTime nowUtc) => AcceptedAtUtc is null && nowUtc < ExpiresAtUtc;

    /// <exception cref="InvalidOperationException">The invitation was used or has expired.</exception>
    public void Accept(DateTime nowUtc)
    {
        if (!CanBeAcceptedAt(nowUtc))
        {
            throw new InvalidOperationException("This invitation was used or has expired.");
        }

        AcceptedAtUtc = nowUtc;
    }
}
