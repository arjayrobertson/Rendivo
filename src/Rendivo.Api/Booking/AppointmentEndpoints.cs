using Rendivo.Api.Auth;
using Rendivo.Api.Errors;
using Rendivo.Api.Tenancy;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Booking;

namespace Rendivo.Api.Booking;

/// <param name="StartUtc">A slot from availability, in UTC ending in <c>Z</c>.</param>
public sealed record BookAppointmentRequest(Guid? ServiceId, Guid? StaffMemberId, DateTime? StartUtc, CustomerRequest? Customer);

/// <param name="Email">Finds the business's customer with this email, or adds one.</param>
public sealed record CustomerRequest(string Name, string Email, string? Phone);

/// <param name="StaffMemberId">Another staff member who offers the service; the current one when omitted.</param>
/// <param name="Version">The appointment's <c>version</c>; the change fails if someone changed it since.</param>
public sealed record RescheduleAppointmentRequest(DateTime? StartUtc, Guid? StaffMemberId, string? Version);

/// <param name="Version">The appointment's <c>version</c>; the change fails if someone changed it since.</param>
public sealed record AppointmentChangeRequest(string? Version);

/// <summary>Appointments, for owners and staff (F-024, F-027, F-031, F-032, F-041–F-043).</summary>
internal static class AppointmentEndpoints
{
    public static IEndpointRouteBuilder MapAppointmentEndpoints(this IEndpointRouteBuilder app)
    {
        var owners = app.MapGroup("/appointments").WithTags("Appointments").RequireAuthorization(Policies.TenantOwner);
        var staff = app.MapGroup("/appointments").WithTags("Appointments").RequireAuthorization(Policies.TenantStaff);

        owners.MapPost(string.Empty, Book)
            .WithName("BookAppointment")
            .WithSummary("Book an appointment for a customer")
            .WithDescription(
                "For walk-ins and phone bookings: confirmed at once. The start must be a slot availability offers. "
                + "Owners only.")
            .Produces<AppointmentResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesAuthProblems();

        owners.MapPost("/{appointmentId:guid}/reschedule", Reschedule)
            .WithName("RescheduleAppointment")
            .WithSummary("Move an appointment")
            .WithDescription(
                "Keeps the appointment, its price, and its length. The new time must pass every booking rule; inside "
                + "the cancellation deadline the move is flagged late. Owners only.")
            .Produces<AppointmentResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesAuthProblems();

        owners.MapPost("/{appointmentId:guid}/cancel", Cancel)
            .WithName("CancelAppointment")
            .WithSummary("Cancel an appointment")
            .WithDescription("Inside the cancellation deadline it's flagged late. Owners only.")
            .Produces<AppointmentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesAuthProblems();

        staff.MapGet(string.Empty, List)
            .WithName("ListAppointments")
            .WithSummary("List appointments")
            .WithDescription(
                "Appointments overlapping `fromUtc`–`toUtc` (default: the next 7 days; at most 92), in every status. "
                + "Owners see all, or one staff member's; staff see their own.")
            .Produces<IReadOnlyList<AppointmentResponse>>()
            .ProducesValidationProblem()
            .ProducesAuthProblems();

        staff.MapGet("/{appointmentId:guid}", Get)
            .WithName("GetAppointment")
            .WithSummary("Get an appointment")
            .Produces<AppointmentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        staff.MapGet("/{appointmentId:guid}/history", GetHistory)
            .WithName("GetAppointmentHistory")
            .WithSummary("Get an appointment's history")
            .WithDescription(
                "Every change since it was booked, oldest first: what changed, when, who made it, and the status, staff "
                + "member, and start afterwards. Owners, or the appointment's staff member.")
            .Produces<IReadOnlyList<AppointmentHistoryEntryResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        staff.MapPost("/{appointmentId:guid}/complete", Complete)
            .WithName("CompleteAppointment")
            .WithSummary("Mark an appointment completed")
            .WithDescription("Only a confirmed appointment that has started. Owners, or the appointment's staff member.")
            .Produces<AppointmentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesAuthProblems();

        staff.MapPost("/{appointmentId:guid}/no-show", NoShow)
            .WithName("MarkAppointmentNoShow")
            .WithSummary("Mark an appointment a no-show")
            .WithDescription("Only a confirmed appointment that has started. Owners, or the appointment's staff member.")
            .Produces<AppointmentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesAuthProblems();

        return app;
    }

    private static async Task<IResult> Book(BookAppointmentRequest request, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var customer = request.Customer is { } details ? new CustomerDetails(details.Name, details.Email, details.Phone) : null;
        var appointment = await dispatcher.Send(
            new BookAppointmentCommand(request.ServiceId, request.StaffMemberId, request.StartUtc, customer), cancellationToken);

        return appointment.ToHttpResult(booked => TypedResults.Created($"/appointments/{booked.Id}", booked));
    }

    private static async Task<IResult> Reschedule(
        Guid appointmentId,
        RescheduleAppointmentRequest request,
        IDispatcher dispatcher,
        CancellationToken cancellationToken) =>
        (await dispatcher.Send(
            new RescheduleAppointmentCommand(appointmentId, request.StartUtc, request.StaffMemberId, request.Version), cancellationToken))
            .ToHttpResult(TypedResults.Ok);

    private static Task<IResult> Cancel(Guid appointmentId, AppointmentChangeRequest? request, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        ChangeAsync(appointmentId, AppointmentChange.Cancel, request, dispatcher, cancellationToken);

    private static Task<IResult> Complete(Guid appointmentId, AppointmentChangeRequest? request, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        ChangeAsync(appointmentId, AppointmentChange.Complete, request, dispatcher, cancellationToken);

    private static Task<IResult> NoShow(Guid appointmentId, AppointmentChangeRequest? request, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        ChangeAsync(appointmentId, AppointmentChange.NoShow, request, dispatcher, cancellationToken);

    private static async Task<IResult> ChangeAsync(
        Guid appointmentId,
        AppointmentChange change,
        AppointmentChangeRequest? request,
        IDispatcher dispatcher,
        CancellationToken cancellationToken) =>
        (await dispatcher.Send(new ChangeAppointmentStatusCommand(appointmentId, change, request?.Version), cancellationToken))
            .ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> List(
        DateTime? fromUtc,
        DateTime? toUtc,
        Guid? staffMemberId,
        IDispatcher dispatcher,
        CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListAppointmentsQuery(fromUtc, toUtc, staffMemberId), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> Get(Guid appointmentId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetAppointmentQuery(appointmentId), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> GetHistory(Guid appointmentId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetAppointmentHistoryQuery(appointmentId), cancellationToken)).ToHttpResult(TypedResults.Ok);
}
