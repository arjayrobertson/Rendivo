using Rendivo.Domain.Common;
using Rendivo.Domain.Users;

namespace Rendivo.Domain.Customers;

/// <summary>
/// A person who books appointments at one tenant. One record per email per tenant. A guest has no account; a
/// registered customer is linked to one (AUTH-012).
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

    /// <summary>When the customer proved they receive mail at <see cref="Email"/>, or null if they haven't (GST-007).</summary>
    public DateTime? EmailVerifiedAtUtc { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>Has no account. Guest bookings are limited per day (GST-003).</summary>
    public bool IsGuest => UserId is null;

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

    /// <summary>Links the customer to the account with the same email at this business (AUTH-012).</summary>
    /// <exception cref="InvalidOperationException">The customer is already linked to another account.</exception>
    public void LinkAccount(Guid userId)
    {
        if (UserId is { } linked && linked != userId)
        {
            throw new InvalidOperationException("This customer is linked to another account.");
        }

        UserId = userId;
    }

    /// <summary>Records that the customer proved they receive mail at their email. The first time is kept.</summary>
    public void MarkEmailVerified(DateTime nowUtc)
    {
        if (EmailVerifiedAtUtc is not null)
        {
            return;
        }

        EmailVerifiedAtUtc = nowUtc;
        Raise(new CustomerEmailVerified(Id, TenantId, nowUtc));
    }
}
