using FluentValidation;
using Rendivo.Domain.Catalog;

namespace Rendivo.Application.Catalog;

/// <summary>The rules of SVC-001, shared by creating and changing a service.</summary>
internal static class ServiceValidation
{
    public static readonly int MaxDurationMinutes = (int)Service.MaxDuration.TotalMinutes;
    public static readonly int MaxBufferMinutes = (int)Service.MaxBuffer.TotalMinutes;

    public static void ValidServiceName<T>(this IRuleBuilder<T, string> rule) => rule
        .NotEmpty().WithMessage("Enter the service name.")
        .Must(name => name.Trim().Length <= Service.NameMaxLength)
        .WithMessage($"Use at most {Service.NameMaxLength} characters.");

    public static void ValidDurationMinutes<T>(this IRuleBuilder<T, int?> rule) => rule
        .NotNull().WithMessage("Enter how long the service takes, in minutes.")
        .InclusiveBetween(1, MaxDurationMinutes)
        .WithMessage($"Use 1 to {MaxDurationMinutes} minutes.");

    public static void ValidBufferMinutes<T>(this IRuleBuilder<T, int?> rule) => rule
        .NotNull().WithMessage("Enter the buffer after the service, in minutes. Use 0 for none.")
        .InclusiveBetween(0, MaxBufferMinutes)
        .WithMessage($"Use 0 to {MaxBufferMinutes} minutes.");

    public static void ValidPrice<T>(this IRuleBuilder<T, decimal?> rule) => rule
        .NotNull().WithMessage("Enter the price in PHP. Use 0 for free.")
        .InclusiveBetween(0m, Service.MaxPrice)
        .WithMessage($"Use 0 to {Service.MaxPrice:N0} PHP.")
        .Must(price => decimal.Round(price!.Value, 2) == price)
        .WithMessage("Use at most two decimal places.");
}
