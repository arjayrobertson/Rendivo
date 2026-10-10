using Rendivo.Api.Errors;
using Rendivo.Api.RateLimiting;
using Rendivo.Api.Tenancy;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Scheduling;

namespace Rendivo.Api.Scheduling;

/// <summary>What a business's booking pages show, without signing in (F-040, F-047).</summary>
internal static class BookingPageEndpoints
{
    // Each handler declares the slug parameter so OpenAPI documents it; TenantRouteFilter has already resolved it.
    public static IEndpointRouteBuilder MapBookingPageEndpoints(this IEndpointRouteBuilder app)
    {
        var pages = app.MapTenantRoute().WithTags("Public");

        pages.MapGet("/services", ListServices)
            .AllowAnonymous()
            .RequirePublicRateLimit()
            .WithName("ListPublicServices")
            .WithSummary("List a business's services")
            .WithDescription("Active services by name, with duration and price.")
            .Produces<IReadOnlyList<PublicServiceResponse>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        pages.MapGet("/staff", ListStaff)
            .AllowAnonymous()
            .RequirePublicRateLimit()
            .WithName("ListPublicStaff")
            .WithSummary("List a business's staff")
            .WithDescription("Active staff members by name; with `serviceId`, only those who offer that service.")
            .Produces<IReadOnlyList<PublicStaffMemberResponse>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        pages.MapGet("/availability", GetAvailability)
            .AllowAnonymous()
            .RequirePublicRateLimit()
            .WithName("GetAvailability")
            .WithSummary("Get available slots")
            .WithDescription(
                "Slots for one service with one staff member on one date in the business's time zone (`date` as "
                + "yyyy-MM-dd). Times are UTC; `timeZoneId` lets clients show them in local time. A slot can still be "
                + "taken before it's booked.")
            .Produces<AvailabilityResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    private static async Task<IResult> ListServices(string slug, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListPublicServicesQuery(), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> ListStaff(string slug, Guid? serviceId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListPublicStaffQuery(serviceId), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> GetAvailability(
        string slug,
        Guid? serviceId,
        Guid? staffMemberId,
        DateOnly? date,
        IDispatcher dispatcher,
        CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetAvailabilityQuery(serviceId, staffMemberId, date), cancellationToken)).ToHttpResult(TypedResults.Ok);
}
