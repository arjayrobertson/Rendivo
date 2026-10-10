using Rendivo.Domain.Catalog;

namespace Rendivo.Application.Catalog;

/// <summary>A service. Durations are whole minutes; the price and deposit are in PHP.</summary>
public sealed record ServiceResponse(Guid Id, string Name, int DurationMinutes, int BufferMinutes, decimal Price, bool IsActive, decimal Deposit)
{
    internal static ServiceResponse From(Service service) => new(
        service.Id,
        service.Name,
        (int)service.Duration.TotalMinutes,
        (int)service.Buffer.TotalMinutes,
        service.Price,
        service.IsActive,
        service.Deposit);
}
