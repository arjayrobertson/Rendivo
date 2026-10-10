using Rendivo.Api.Errors;
using Rendivo.Api.RateLimiting;
using Rendivo.Api.Tenancy;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Auth;
using Rendivo.Application.Customers;

namespace Rendivo.Api.Customers;

/// <param name="Email">A new account's email, or an existing account's, which then needs its password.</param>
public sealed record RegisterCustomerRequest(string Name, string Email, string? Phone, string Password);

/// <summary>Customer accounts at a business (F-049).</summary>
internal static class CustomerAccountEndpoints
{
    public static IEndpointRouteBuilder MapCustomerAccountEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapTenantRoute()
            .WithTags("Customer accounts")
            .MapPost("/customers", Register)
            .AllowAnonymous()
            .RequireAccountsRateLimit()
            .WithName("RegisterCustomer")
            .WithSummary("Create a customer account at a business")
            .WithDescription(
                "Creates the account, or adds the business to an existing account, which needs its password, and "
                + "returns a session in the business. The business's earlier bookings for this email show once the "
                + "email is verified.")
            .Produces<SessionResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    // The slug parameter is declared so OpenAPI documents it; TenantRouteFilter has already resolved the tenant.
    private static async Task<IResult> Register(string slug, RegisterCustomerRequest request, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new RegisterCustomerCommand(request.Name, request.Email, request.Phone, request.Password), cancellationToken))
            .ToHttpResult(TypedResults.Ok);
}
