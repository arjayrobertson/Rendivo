using FluentValidation.Results;
using Rendivo.Domain.Common;

namespace Rendivo.Application.Abstractions.Validation;

/// <summary>A request that fails validation, with messages per field (error code <c>Validation</c>).</summary>
public sealed record ValidationError(IReadOnlyDictionary<string, string[]> Errors)
    : Error(ValidationError.ErrorCode, "Some details are missing or invalid. Please check them and try again.", ErrorKind.Validation)
{
    public const string ErrorCode = "Validation";

    public static ValidationError From(IEnumerable<ValidationFailure> failures) =>
        new(failures
            .GroupBy(failure => failure.PropertyName, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Select(failure => failure.ErrorMessage).Distinct(StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal));
}
