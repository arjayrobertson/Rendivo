using System.Text.Json;
using Rendivo.Application.Abstractions.Validation;
using Rendivo.Domain.Common;

namespace Rendivo.Api.Errors;

internal static class ResultExtensions
{
    /// <summary>The success response from <paramref name="onSuccess"/>, or the error as Problem Details.</summary>
    public static IResult ToHttpResult<T>(this Result<T> result, Func<T, IResult> onSuccess) =>
        result.IsSuccess ? onSuccess(result.Value) : result.Error.ToProblem();

    public static IResult ToProblem(this Error error)
    {
        var extensions = new Dictionary<string, object?> { [ProblemCodes.ExtensionKey] = error.Code };

        return error is ValidationError validation
            ? TypedResults.ValidationProblem(CamelCaseFields(validation.Errors), detail: error.Message, extensions: extensions)
            : TypedResults.Problem(detail: error.Message, statusCode: StatusCodeFor(error.Kind), extensions: extensions);
    }

    public static int StatusCodeFor(ErrorKind kind) => kind switch
    {
        ErrorKind.Validation => StatusCodes.Status400BadRequest,
        ErrorKind.Unauthorized => StatusCodes.Status401Unauthorized,
        ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
        ErrorKind.NotFound => StatusCodes.Status404NotFound,
        ErrorKind.Conflict => StatusCodes.Status409Conflict,
        ErrorKind.Gone => StatusCodes.Status410Gone,
        ErrorKind.RuleViolation => StatusCodes.Status422UnprocessableEntity,
        ErrorKind.TooManyRequests => StatusCodes.Status429TooManyRequests,
        ErrorKind.Unavailable => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError,
    };

    // Field names as they appear in JSON: "LeadTimeMinutes" becomes "leadTimeMinutes".
    private static Dictionary<string, string[]> CamelCaseFields(IReadOnlyDictionary<string, string[]> errors) =>
        errors.ToDictionary(
            pair => string.Join('.', pair.Key.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName)),
            pair => pair.Value);
}
