using Rendivo.Api.Auth;
using Rendivo.Api.Errors;
using Rendivo.Api.RateLimiting;
using Rendivo.Api.Tenancy;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Auth;
using Rendivo.Application.Staff;

namespace Rendivo.Api.Staff;

public sealed record StaffMemberRequest(string DisplayName);

/// <param name="ServiceIds">Every service the staff member offers; an empty list for none.</param>
public sealed record AssignStaffServicesRequest(IReadOnlyList<Guid> ServiceIds);

/// <param name="Ranges">The whole week. Days without ranges are days off.</param>
public sealed record WorkingHoursRequest(IReadOnlyList<WorkingHoursRangeRequest> Ranges);

/// <param name="Start">Local time as 24-hour <c>HH:mm</c>, such as <c>09:00</c>.</param>
/// <param name="End">Local time as 24-hour <c>HH:mm</c>, later than <paramref name="Start"/> on the same day.</param>
public sealed record WorkingHoursRangeRequest(DayOfWeek? DayOfWeek, string Start, string End);

/// <param name="StartUtc">The first unavailable instant, in UTC, ending in <c>Z</c>.</param>
/// <param name="EndUtc">The instant the staff member is available again, in UTC, ending in <c>Z</c>.</param>
public sealed record TimeOffRequest(DateTime? StartUtc, DateTime? EndUtc, string? Reason);

/// <param name="Email">The staff member's email. If it already has a Rendivo account, the password must be that account's.</param>
public sealed record AcceptStaffInvitationRequest(string Code, string Email, string Password);

/// <summary>Staff members, their services, working hours, time off, and invitations (F-022, F-023, F-026, F-030).</summary>
internal static class StaffEndpoints
{
    public static IEndpointRouteBuilder MapStaffEndpoints(this IEndpointRouteBuilder app)
    {
        MapOwnerEndpoints(app.MapGroup("/staff").WithTags("Staff").RequireAuthorization(Policies.TenantOwner));
        MapScheduleEndpoints(app.MapGroup("/staff").WithTags("Staff schedules").RequireAuthorization(Policies.TenantStaff));

        app.MapTenantRoute()
            .WithTags("Staff")
            .MapPost("/staff-invitations/accept", AcceptInvitation)
            .AllowAnonymous()
            .RequireAccountsRateLimit()
            .WithName("AcceptStaffInvitation")
            .WithSummary("Accept a staff invitation")
            .WithDescription(
                "Links the staff member to the account with `email`, creating the account if it's new; an existing "
                + "account needs its password. Returns a session in the business. Each code works once.")
            .Produces<SessionResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static void MapOwnerEndpoints(RouteGroupBuilder staff)
    {
        staff.MapGet(string.Empty, List)
            .WithName("ListStaff")
            .WithSummary("List staff members")
            .Produces<IReadOnlyList<StaffMemberResponse>>()
            .ProducesAuthProblems();

        staff.MapPost(string.Empty, Create)
            .WithName("CreateStaffMember")
            .WithSummary("Add a staff member")
            .WithDescription("Staff members start without an account; invite them to sign in.")
            .Produces<StaffMemberResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesAuthProblems();

        staff.MapGet("/{staffMemberId:guid}", Get)
            .WithName("GetStaffMember")
            .WithSummary("Get a staff member")
            .Produces<StaffMemberResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        staff.MapPut("/{staffMemberId:guid}", Rename)
            .WithName("RenameStaffMember")
            .WithSummary("Rename a staff member")
            .Produces<StaffMemberResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        staff.MapPost("/{staffMemberId:guid}/deactivate", Deactivate)
            .WithName("DeactivateStaffMember")
            .WithSummary("Deactivate a staff member")
            .WithDescription("An inactive staff member can't be booked. Staff members are never deleted.")
            .Produces<StaffMemberResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        staff.MapPost("/{staffMemberId:guid}/activate", Activate)
            .WithName("ActivateStaffMember")
            .WithSummary("Reactivate a staff member")
            .Produces<StaffMemberResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        staff.MapPut("/{staffMemberId:guid}/services", AssignServices)
            .WithName("AssignStaffServices")
            .WithSummary("Set the services a staff member offers")
            .Produces<StaffMemberResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        staff.MapPut("/{staffMemberId:guid}/working-hours", SetWorkingHours)
            .WithName("SetWorkingHours")
            .WithSummary("Set a staff member's working hours")
            .WithDescription(
                "Replaces the whole week. Times are local to the business; ranges on the same day must not overlap, "
                + "and each ends after it starts on the same day.")
            .Produces<WorkingHoursResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        staff.MapPost("/{staffMemberId:guid}/invitation", CreateInvitation)
            .WithName("CreateStaffInvitation")
            .WithSummary("Invite a staff member to sign in")
            .WithDescription(
                "Returns a one-time code, valid for 7 days, that the staff member uses to create or link their account. "
                + "The code is shown only in this response, and replaces any earlier unused code.")
            .Produces<StaffInvitationResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesAuthProblems();
    }

    private static void MapScheduleEndpoints(RouteGroupBuilder staff)
    {
        staff.MapGet("/me", GetMine)
            .WithName("GetMyStaffProfile")
            .WithSummary("Get your own staff profile")
            .Produces<StaffMemberResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        staff.MapGet("/{staffMemberId:guid}/working-hours", GetWorkingHours)
            .WithName("GetWorkingHours")
            .WithSummary("Get a staff member's working hours")
            .WithDescription("Owners see anyone's; staff see their own.")
            .Produces<WorkingHoursResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        staff.MapGet("/{staffMemberId:guid}/time-off", ListTimeOff)
            .WithName("ListTimeOff")
            .WithSummary("List a staff member's time off")
            .WithDescription("Time off that hasn't ended by `fromUtc` (default: now), earliest first. Owners see anyone's; staff see their own.")
            .Produces<IReadOnlyList<TimeOffResponse>>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        staff.MapPost("/{staffMemberId:guid}/time-off", AddTimeOff)
            .WithName("AddTimeOff")
            .WithSummary("Add time off")
            .WithDescription(
                "Owners add anyone's; staff add their own. It may span several days. Appointments inside it aren't "
                + "cancelled; the response lists them so they can be moved or cancelled.")
            .Produces<AddedTimeOffResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        staff.MapDelete("/{staffMemberId:guid}/time-off/{timeOffId:guid}", RemoveTimeOff)
            .WithName("RemoveTimeOff")
            .WithSummary("Remove time off")
            .WithDescription("Owners remove anyone's; staff remove their own.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();
    }

    private static async Task<IResult> List(IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListStaffQuery(), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> Create(StaffMemberRequest request, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new CreateStaffMemberCommand(request.DisplayName), cancellationToken))
            .ToHttpResult(created => TypedResults.Created($"/staff/{created.Id}", created));

    private static async Task<IResult> Get(Guid staffMemberId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetStaffMemberQuery(staffMemberId), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> Rename(Guid staffMemberId, StaffMemberRequest request, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new RenameStaffMemberCommand(staffMemberId, request.DisplayName), cancellationToken))
            .ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> Deactivate(Guid staffMemberId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new SetStaffMemberActiveCommand(staffMemberId, IsActive: false), cancellationToken))
            .ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> Activate(Guid staffMemberId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new SetStaffMemberActiveCommand(staffMemberId, IsActive: true), cancellationToken))
            .ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> AssignServices(
        Guid staffMemberId,
        AssignStaffServicesRequest request,
        IDispatcher dispatcher,
        CancellationToken cancellationToken) =>
        (await dispatcher.Send(new AssignStaffServicesCommand(staffMemberId, request.ServiceIds), cancellationToken))
            .ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> SetWorkingHours(
        Guid staffMemberId,
        WorkingHoursRequest request,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var ranges = request.Ranges?.Select(range => new WorkingHoursRangeInput(range.DayOfWeek, range.Start, range.End)).ToList();
        var hours = await dispatcher.Send(new SetWorkingHoursCommand(staffMemberId, ranges!), cancellationToken);

        return hours.ToHttpResult(TypedResults.Ok);
    }

    private static async Task<IResult> CreateInvitation(Guid staffMemberId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new CreateStaffInvitationCommand(staffMemberId), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> GetMine(IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetMyStaffProfileQuery(), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> GetWorkingHours(Guid staffMemberId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetWorkingHoursQuery(staffMemberId), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> ListTimeOff(Guid staffMemberId, DateTime? fromUtc, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListTimeOffQuery(staffMemberId, fromUtc), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> AddTimeOff(Guid staffMemberId, TimeOffRequest request, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new AddTimeOffCommand(staffMemberId, request.StartUtc, request.EndUtc, request.Reason), cancellationToken))
            .ToHttpResult(added => TypedResults.Created($"/staff/{staffMemberId}/time-off/{added.TimeOff.Id}", added));

    private static async Task<IResult> RemoveTimeOff(Guid staffMemberId, Guid timeOffId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new RemoveTimeOffCommand(staffMemberId, timeOffId), cancellationToken))
            .ToHttpResult(_ => TypedResults.NoContent());

    // The slug parameter is declared so OpenAPI documents it; TenantRouteFilter has already resolved the tenant.
    private static async Task<IResult> AcceptInvitation(
        string slug,
        AcceptStaffInvitationRequest request,
        IDispatcher dispatcher,
        CancellationToken cancellationToken) =>
        (await dispatcher.Send(new AcceptStaffInvitationCommand(request.Code, request.Email, request.Password), cancellationToken))
            .ToHttpResult(TypedResults.Ok);
}
