namespace Rendivo.Api.Errors;

internal static class ProblemDetailsSetup
{
    /// <summary>RFC 7807 Problem Details for every error, each with an <c>instance</c> and a <c>code</c>.</summary>
    public static IServiceCollection AddRendivoProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            var problem = context.ProblemDetails;
            var request = context.HttpContext.Request;

            problem.Instance ??= $"{request.Method} {request.Path}";
            problem.Extensions.TryAdd(
                ProblemCodes.ExtensionKey,
                ProblemCodes.ForStatus(problem.Status ?? context.HttpContext.Response.StatusCode));
        });
        services.AddExceptionHandler<UniqueConstraintExceptionHandler>();

        // A malformed request (for example invalid JSON) is a 400 in every environment. By default Development
        // throws instead, which the exception handler would turn into a 500.
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

        return services;
    }
}
