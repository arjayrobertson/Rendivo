using Rendivo.Api.Auth;
using Rendivo.Api.Errors;
using Rendivo.Api.Tenancy;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Catalog;

namespace Rendivo.Api.Catalog;

/// <param name="DurationMinutes">How long the service takes: 1 to 720 minutes.</param>
/// <param name="BufferMinutes">Time blocked after it before the next appointment: 0 to 240 minutes.</param>
/// <param name="Price">In PHP, with at most two decimal places.</param>
public sealed record ServiceRequest(string Name, int? DurationMinutes, int? BufferMinutes, decimal? Price, decimal? Deposit = null);

/// <summary>The business's services (F-021). Owners only.</summary>
internal static class ServiceEndpoints
{
    public static IEndpointRouteBuilder MapServiceEndpoints(this IEndpointRouteBuilder app)
    {
        var services = app.MapGroup("/services")
            .WithTags("Services")
            .RequireAuthorization(Policies.TenantOwner);

        services.MapGet(string.Empty, List)
            .WithName("ListServices")
            .WithSummary("List services")
            .WithDescription("Ordered by name. Inactive services are included only with `includeInactive=true`.")
            .Produces<IReadOnlyList<ServiceResponse>>()
            .ProducesAuthProblems();

        services.MapPost(string.Empty, Create)
            .WithName("CreateService")
            .WithSummary("Add a service")
            .Produces<ServiceResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesAuthProblems();

        services.MapGet("/{serviceId:guid}", Get)
            .WithName("GetService")
            .WithSummary("Get a service")
            .Produces<ServiceResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        services.MapPut("/{serviceId:guid}", Update)
            .WithName("UpdateService")
            .WithSummary("Change a service")
            .WithDescription("Appointments already booked keep the duration, buffer, and price they were booked with.")
            .Produces<ServiceResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        services.MapPost("/{serviceId:guid}/deactivate", Deactivate)
            .WithName("DeactivateService")
            .WithSummary("Deactivate a service")
            .WithDescription("An inactive service can't be booked. Services are never deleted.")
            .Produces<ServiceResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        services.MapPost("/{serviceId:guid}/activate", Activate)
            .WithName("ActivateService")
            .WithSummary("Reactivate a service")
            .Produces<ServiceResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        return app;
    }

    private static async Task<IResult> List(bool? includeInactive, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListServicesQuery(includeInactive ?? false), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> Create(ServiceRequest request, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var service = await dispatcher.Send(
            new CreateServiceCommand(request.Name, request.DurationMinutes, request.BufferMinutes, request.Price, request.Deposit),
            cancellationToken);

        return service.ToHttpResult(created => TypedResults.Created($"/services/{created.Id}", created));
    }

    private static async Task<IResult> Get(Guid serviceId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetServiceQuery(serviceId), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> Update(Guid serviceId, ServiceRequest request, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var service = await dispatcher.Send(
            new UpdateServiceCommand(serviceId, request.Name, request.DurationMinutes, request.BufferMinutes, request.Price, request.Deposit),
            cancellationToken);

        return service.ToHttpResult(TypedResults.Ok);
    }

    private static async Task<IResult> Deactivate(Guid serviceId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new SetServiceActiveCommand(serviceId, IsActive: false), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> Activate(Guid serviceId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new SetServiceActiveCommand(serviceId, IsActive: true), cancellationToken)).ToHttpResult(TypedResults.Ok);
}
