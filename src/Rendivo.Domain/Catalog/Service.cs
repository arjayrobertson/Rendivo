using Rendivo.Domain.Common;

namespace Rendivo.Domain.Catalog;

/// <summary>Something a tenant offers, such as a 30-minute cleaning (SVC-001).</summary>
public sealed class Service : Entity, ITenantOwned
{
    public const int NameMaxLength = 100;
    public const decimal MaxPrice = 1_000_000m;
    public static readonly TimeSpan MaxDuration = TimeSpan.FromHours(12);
    public static readonly TimeSpan MaxBuffer = TimeSpan.FromHours(4);

    private Service(Guid id, Guid tenantId, DateTime createdAtUtc)
        : base(id)
    {
        TenantId = tenantId;
        Name = string.Empty;
        IsActive = true;
        CreatedAtUtc = createdAtUtc;
    }

    // For EF Core.
    private Service()
    {
        Name = null!;
    }

    public Guid TenantId { get; private set; }

    public string Name { get; private set; }

    /// <summary>How long the service takes, in whole minutes, more than zero.</summary>
    public TimeSpan Duration { get; private set; }

    /// <summary>Time blocked after the service before the staff member's next appointment, in whole minutes.</summary>
    public TimeSpan Buffer { get; private set; }

    /// <summary>The price in PHP, with at most two decimal places.</summary>
    public decimal Price { get; private set; }

    /// <summary>
    /// What guests and customers pay when they book, in PHP, from 0 (none) up to the price (DEP-001). Owners' bookings
    /// take none.
    /// </summary>
    public decimal Deposit { get; private set; }

    /// <summary>Inactive services can't be booked or shown in availability (SVC-002).</summary>
    public bool IsActive { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public static Service Create(Guid tenantId, string name, TimeSpan duration, TimeSpan buffer, decimal price, DateTime nowUtc, decimal deposit = 0m)
    {
        var service = new Service(NewId(), tenantId, nowUtc);
        service.Update(name, duration, buffer, price, deposit);

        return service;
    }

    /// <summary>
    /// Changes the service for appointments booked afterwards; existing appointments keep the duration, buffer,
    /// price, and deposit they were booked with (SVC-003).
    /// </summary>
    public void Update(string name, TimeSpan duration, TimeSpan buffer, decimal price, decimal deposit = 0m)
    {
        var trimmedName = name.Trim();
        ArgumentException.ThrowIfNullOrEmpty(trimmedName, nameof(name));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmedName.Length, NameMaxLength, nameof(name));
        Durations.EnsureWholeMinutesBetween(duration, TimeSpan.FromMinutes(1), MaxDuration, nameof(duration));
        Durations.EnsureWholeMinutesBetween(buffer, TimeSpan.Zero, MaxBuffer, nameof(buffer));
        if (price is < 0 or > MaxPrice || decimal.Round(price, 2) != price)
        {
            throw new ArgumentOutOfRangeException(nameof(price), price, $"Must be 0 to {MaxPrice} with at most two decimal places.");
        }

        if (deposit < 0 || deposit > price || decimal.Round(deposit, 2) != deposit)
        {
            throw new ArgumentOutOfRangeException(nameof(deposit), deposit, "Must be 0 to the price, with at most two decimal places.");
        }

        Name = trimmedName;
        Duration = duration;
        Buffer = buffer;
        Price = price;
        Deposit = deposit;
    }

    /// <summary>Services are never deleted, so past appointments keep theirs (SVC-004).</summary>
    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
