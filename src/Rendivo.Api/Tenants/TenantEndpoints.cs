using Rendivo.Api.Auth;
using Rendivo.Api.Errors;
using Rendivo.Api.RateLimiting;
using Rendivo.Api.Tenancy;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Auth;
using Rendivo.Application.Tenants;

namespace Rendivo.Api.Tenants;

/// <param name="Slug">The web address in <c>/t/{slug}</c>. Made from the business name when omitted.</param>
/// <param name="TimeZoneId">An IANA time zone ID. <c>Asia/Manila</c> when omitted.</param>
/// <param name="Email">The owner's email. If it already has a Rendivo account, the password must be that account's.</param>
public sealed record RegisterTenantRequest(string BusinessName, string? Slug, string? TimeZoneId, string Email, string Password);

/// <summary>Every setting is required; the slug can't be changed.</summary>
public sealed record UpdateTenantSettingsRequest(
    string Name,
    string TimeZoneId,
    int? LeadTimeMinutes,
    int? BookingWindowDays,
    int? CancellationDeadlineMinutes,
    int? MaxGuestBookingsPerDay,
    int? SlotIntervalMinutes);

internal static class TenantEndpoints
{
    public static IEndpointRouteBuilder MapTenantEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/tenants", RegisterTenant)
            .WithTags("Tenants")
            .AllowAnonymous()
            .RequireAccountsRateLimit()
            .WithName("RegisterTenant")
            .WithSummary("Register a business")
            .WithDescription(
                "Creates a business with the default settings and makes the account with `email` its owner, creating "
                + "the account if it's new. Returns a session in the new business.")
            .Produces<SessionResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict);

        app.MapTenantRoute()
            .WithTags("Public")
            .MapGet(string.Empty, GetPublicProfile)
            .AllowAnonymous()
            .RequirePublicRateLimit()
            .WithName("GetPublicTenantProfile")
            .WithSummary("Get a business's public profile")
            .WithDescription("The name and time zone of the business the slug names, for its booking pages.")
            .Produces<PublicTenantProfileResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        var settings = app.MapGroup("/tenant/settings")
            .WithTags("Tenant settings")
            .RequireAuthorization(Policies.TenantOwner);

        settings.MapGet(string.Empty, GetSettings)
            .WithName("GetTenantSettings")
            .WithSummary("Get the business's settings")
            .WithDescription("Settings of the business your token names. Owners only.")
            .Produces<TenantSettingsResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        settings.MapPut(string.Empty, UpdateSettings)
            .WithName("UpdateTenantSettings")
            .WithSummary("Change the business's settings")
            .WithDescription(
                "Replaces the settings of the business your token names. They apply to bookings and changes made "
                + "afterwards; existing appointments aren't re-checked. Owners only.")
            .Produces<TenantSettingsResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return app;
    }

    private static async Task<IResult> RegisterTenant(RegisterTenantRequest request, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var session = await dispatcher.Send(
            new RegisterTenantCommand(request.BusinessName, request.Slug, request.TimeZoneId, request.Email, request.Password),
            cancellationToken);

        return session.ToHttpResult(value => TypedResults.Created($"/t/{value.Tenant!.Slug}", value));
    }

    // The slug parameter is declared so OpenAPI documents it; TenantRouteFilter has already resolved it into the
    // current tenant.
    private static async Task<IResult> GetPublicProfile(string slug, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var profile = await dispatcher.Query(new GetPublicTenantProfileQuery(), cancellationToken);

        return profile.ToHttpResult(TypedResults.Ok);
    }

    private static async Task<IResult> GetSettings(IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var settings = await dispatcher.Query(new GetTenantSettingsQuery(), cancellationToken);

        return settings.ToHttpResult(TypedResults.Ok);
    }

    private static async Task<IResult> UpdateSettings(UpdateTenantSettingsRequest request, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var settings = await dispatcher.Send(
            new UpdateTenantSettingsCommand(
                request.Name,
                request.TimeZoneId,
                request.LeadTimeMinutes,
                request.BookingWindowDays,
                request.CancellationDeadlineMinutes,
                request.MaxGuestBookingsPerDay,
                request.SlotIntervalMinutes),
            cancellationToken);

        return settings.ToHttpResult(TypedResults.Ok);
    }
}
