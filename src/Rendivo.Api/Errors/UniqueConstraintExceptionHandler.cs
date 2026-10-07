using Microsoft.AspNetCore.Diagnostics;
using Rendivo.Application.Abstractions.Data;

namespace Rendivo.Api.Errors;

/// <summary>
/// Returns <c>409 Conflict</c> when a simultaneous request won a race for a unique value, such as a slug.
/// Retrying gets the specific error, because the check before saving then sees the other request's data.
/// </summary>
internal sealed class UniqueConstraintExceptionHandler(IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not UniqueConstraintException)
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
