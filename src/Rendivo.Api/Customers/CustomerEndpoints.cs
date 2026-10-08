using Rendivo.Api.Auth;
using Rendivo.Api.Errors;
using Rendivo.Api.Tenancy;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Customers;

namespace Rendivo.Api.Customers;

/// <summary>The business's customers, for owners (F-028).</summary>
internal static class CustomerEndpoints
{
    public static IEndpointRouteBuilder MapCustomerEndpoints(this IEndpointRouteBuilder app)
    {
        var customers = app.MapGroup("/customers")
            .WithTags("Customers")
            .RequireAuthorization(Policies.TenantOwner);

        customers.MapGet(string.Empty, List)
            .WithName("ListCustomers")
            .WithSummary("List customers")
            .WithDescription(
                "Ordered by name, at most 100, with how many of each customer's appointments were completed and how many "
                + "were no-shows. `search` with an email finds the customer with exactly that email; other text finds "
                + "names containing it. Owners only.")
            .Produces<IReadOnlyList<CustomerRecordResponse>>()
            .ProducesValidationProblem()
            .ProducesAuthProblems();

        customers.MapGet("/{customerId:guid}", Get)
            .WithName("GetCustomer")
            .WithSummary("Get a customer")
            .WithDescription("With how many of their appointments were completed and how many were no-shows. Owners only.")
            .Produces<CustomerRecordResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        return app;
    }

    private static async Task<IResult> List(string? search, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListCustomersQuery(search), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> Get(Guid customerId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetCustomerQuery(customerId), cancellationToken)).ToHttpResult(TypedResults.Ok);
}
