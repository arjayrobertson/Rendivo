using Rendivo.Domain.Common;
using Rendivo.Domain.Users;

namespace Rendivo.Domain.Customers;

/// <summary>
/// A person who books appointments at one tenant. One record per email per tenant. A guest has no account; a
/// registered customer is linked to one (from 1E).
/// </summary>
public sealed class Customer : Entity, ITenantOwned
{
    public const int NameMaxLength = 100;
    public const int PhoneMaxLength = 30;

    private Customer(Guid id, Guid tenantId, string name, EmailAddress email, string? phone, DateTime createdAtUtc)
        : base(id)
    {
        TenantId = tenantId;
        Name = name;
        Email = email;
        Phone = phone;
        CreatedAtUtc = createdAtUtc;
    }

    // For EF Core.
    private Customer()
    {
        Name = null!;
        Email = null!;
    }

    public Guid TenantId { get; private set; }

    /// <summary>The customer's account, or null for a guest.</summary>
    public Guid? UserId { get; private set; }

    public string Name { get; private set; }

    /// <summary>Normalized (AUTH-006); unique per tenant.</summary>
    public EmailAddress Email { get; private set; }

    public string? Phone { get; private set; }

    /// <summary>When the customer proved they receive mail at <see cref="Email"/>, or null if they haven't (1E).</summary>
    public DateTime? EmailVerifiedAtUtc { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public static Customer Create(Guid tenantId, string name, EmailAddress email, string? phone, DateTime nowUtc)
    {
        var trimmedName = name.Trim();
        ArgumentException.ThrowIfNullOrEmpty(trimmedName, nameof(name));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmedName.Length, NameMaxLength, nameof(name));
        var trimmedPhone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
        if (trimmedPhone?.Length > PhoneMaxLength)
        {
            throw new ArgumentOutOfRangeException(nameof(phone), $"Use at most {PhoneMaxLength} characters.");
        }

        return new Customer(NewId(), tenantId, trimmedName, email, trimmedPhone, nowUtc);
    }
}
