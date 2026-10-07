using Microsoft.AspNetCore.Diagnostics;
using Rendivo.Application.Abstractions.Data;

namespace Rendivo.Api.Errors;

/// <summary>
/// Returns <c>409 Conflict</c> when a simultaneous request changed the same data first: it won a race for a unique
/// value, such as a slug, or changed a record this request also changed. Retrying gets the specific error, if any,
/// because the checks before saving then see the other request's change.
/// </summary>
internal sealed class ConflictExceptionHandler(IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not (UniqueConstraintException or ConcurrencyConflictException))
        {
            return false;
        }

        httpContext.Response.StatusCode = StatusCodes.Status409Conflict;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails =
            {
                Status = StatusCodes.Status409Conflict,
                Detail = "This conflicts with a change that was just made. Please try again.",
                Extensions = { [ProblemCodes.ExtensionKey] = ProblemCodes.Conflict },
            },
        });
    }
}
