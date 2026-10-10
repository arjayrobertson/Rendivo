using Rendivo.Api.Errors;
using Rendivo.Api.RateLimiting;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Auth;

namespace Rendivo.Api.Auth;

/// <param name="TenantSlug">The business to sign in to. Without it, the token names your oldest membership.</param>
public sealed record SignInRequest(string Email, string Password, string? TenantSlug);

/// <param name="TenantSlug">A business you're a member of.</param>
public sealed record SwitchTenantRequest(string TenantSlug);

internal static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/auth").WithTags("Authentication");

        auth.MapPost("/sign-in", SignIn)
            .AllowAnonymous()
            .RequireAccountsRateLimit()
            .WithName("SignIn")
            .WithSummary("Sign in")
            .WithDescription(
                "Returns an access token that names one tenant and your role in it. Send it as "
                + "`Authorization: Bearer <accessToken>`. The response lists every business you can switch to.")
            .Produces<SessionResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        auth.MapPost("/switch-tenant", SwitchTenant)
            .RequireAuthorization(Policies.SignedIn)
            .WithName("SwitchTenant")
            .WithSummary("Switch tenant")
            .WithDescription("Returns a new access token for another business you're a member of.")
            .Produces<SessionResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> SignIn(SignInRequest request, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var session = await dispatcher.Send(
            new SignInCommand(request.Email, request.Password, request.TenantSlug), cancellationToken);

        return session.ToHttpResult(TypedResults.Ok);
    }

    private static async Task<IResult> SwitchTenant(SwitchTenantRequest request, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var session = await dispatcher.Send(new SwitchTenantCommand(request.TenantSlug), cancellationToken);

        return session.ToHttpResult(TypedResults.Ok);
    }
}
