using Rendivo.Api.Auth;
using Rendivo.Api.Errors;
using Rendivo.Api.RateLimiting;
using Rendivo.Api.Tenancy;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Booking;
using Rendivo.Application.Customers;

namespace Rendivo.Api.Booking;

/// <param name="StartUtc">A slot from availability, in UTC ending in <c>Z</c>.</param>
public sealed record GuestBookingRequest(Guid? ServiceId, Guid? StaffMemberId, DateTime? StartUtc, GuestRequest? Guest);

/// <param name="Email">Where the code to confirm the booking is sent.</param>
public sealed record GuestRequest(string Name, string Email, string? Phone);

/// <param name="StartUtc">A slot from availability, in UTC ending in <c>Z</c>.</param>
public sealed record CustomerBookingRequest(Guid? ServiceId, Guid? StaffMemberId, DateTime? StartUtc);

/// <param name="Code">The six-digit code from the email.</param>
public sealed record VerificationCodeRequest(string Code);

/// <summary>
/// Booking for yourself at a business: as a guest (F-044), or signed in as its customer (F-041); and seeing,
/// cancelling, and rescheduling your own bookings (F-042, F-043).
/// </summary>
internal static class CustomerBookingEndpoints
{
    private const string ManageTokenDescription =
        " Pass `token`, the secret from the booking's manage link; without the right one, the booking isn't found.";

    public static IEndpointRouteBuilder MapCustomerBookingEndpoints(this IEndpointRouteBuilder app)
    {
        MapGuestEndpoints(app.MapTenantRoute().MapGroup("/appointments").WithTags("Guest bookings"));
        MapCustomerEndpoints(app.MapTenantRoute().MapGroup("/my").WithTags("Customer bookings").RequireAuthorization(Policies.TenantCustomer));

        return app;
    }

    private static void MapGuestEndpoints(RouteGroupBuilder guests)
    {
        guests.MapPost(string.Empty, BookAsGuest)
            .AllowAnonymous()
            .RequirePublicRateLimit()
            .WithName("BookAsGuest")
            .WithSummary("Book as a guest")
            .WithDescription(
                "The booking is `Pending`, holding its time for 15 minutes, and a six-digit code is emailed to the "
                + "guest; confirm it with `/verify`. A guest may hold only so many bookings a day at a business "
                + "(`Booking.RegistrationRequired`), and code emails are rate-limited (`RateLimited`).")
            .Produces<AppointmentResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        guests.MapPost("/{appointmentId:guid}/verify", Verify)
            .AllowAnonymous()
            .RequirePublicRateLimit()
            .WithName("VerifyBooking")
            .WithSummary("Confirm a pending booking with its code")
            .WithDescription(
                "For guests, and customers whose email isn't verified yet. Confirms the booking and verifies the email. "
                + "Returns the booking's manage token, which is also emailed in a link. A code works once, for 10 "
                + "minutes, and stops after 5 wrong attempts.")
            .Produces<VerifiedAppointmentResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status410Gone)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        guests.MapPost("/{appointmentId:guid}/resend-code", ResendCode)
            .AllowAnonymous()
            .RequirePublicRateLimit()
            .WithName("ResendBookingCode")
            .WithSummary("Email a new code for a pending booking")
            .WithDescription("The new code replaces earlier ones. Code emails are rate-limited (`RateLimited`).")
            .Produces<VerificationCodeSentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status410Gone)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        guests.MapGet("/{appointmentId:guid}", GetWithToken)
            .AllowAnonymous()
            .RequirePublicRateLimit()
            .WithName("GetBookingWithLink")
            .WithSummary("Get a booking from its manage link")
            .WithDescription("The address in the confirmation email's link." + ManageTokenDescription)
            .Produces<AppointmentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        guests.MapPost("/{appointmentId:guid}/cancel", CancelWithToken)
            .AllowAnonymous()
            .RequirePublicRateLimit()
            .WithName("CancelBookingWithLink")
            .WithSummary("Cancel a booking from its manage link")
            .WithDescription("Inside the cancellation deadline it's flagged late." + ManageTokenDescription)
            .Produces<AppointmentResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        guests.MapPost("/{appointmentId:guid}/reschedule", RescheduleWithToken)
            .AllowAnonymous()
            .RequirePublicRateLimit()
            .WithName("RescheduleBookingWithLink")
            .WithSummary("Move a booking from its manage link")
            .WithDescription(
                "The new time must pass every booking rule, and a guest's limit on the new date; inside the "
                + "cancellation deadline the move is flagged late." + ManageTokenDescription)
            .Produces<AppointmentResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    }

    private static void MapCustomerEndpoints(RouteGroupBuilder my)
    {
        my.MapPost("/appointments", BookAsCustomer)
            .WithName("BookAsCustomer")
            .WithSummary("Book for yourself")
            .WithDescription(
                "Confirmed at once if your email is verified. Otherwise it's `Pending` and a code is emailed to you, as "
                + "for guests; confirming it verifies your email too.")
            .Produces<AppointmentResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesAuthProblems();

        my.MapGet("/appointments", ListMine)
            .WithName("ListMyBookings")
            .WithSummary("List your bookings")
            .WithDescription("Every booking at this business, in every status, earliest first. Needs a verified email.")
            .Produces<IReadOnlyList<AppointmentResponse>>()
            .ProducesAuthProblems();

        my.MapGet("/appointments/{appointmentId:guid}", GetMine)
            .WithName("GetMyBooking")
            .WithSummary("Get one of your bookings")
            .WithDescription("Needs a verified email.")
            .Produces<AppointmentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesAuthProblems();

        my.MapPost("/appointments/{appointmentId:guid}/cancel", CancelMine)
            .WithName("CancelMyBooking")
            .WithSummary("Cancel one of your bookings")
            .WithDescription("Inside the cancellation deadline it's flagged late. Needs a verified email.")
            .Produces<AppointmentResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesAuthProblems();

        my.MapPost("/appointments/{appointmentId:guid}/reschedule", RescheduleMine)
            .WithName("RescheduleMyBooking")
            .WithSummary("Move one of your bookings")
            .WithDescription(
                "The new time must pass every booking rule; inside the cancellation deadline the move is flagged late. "
                + "Needs a verified email.")
            .Produces<AppointmentResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesAuthProblems();

        my.MapPost("/email-verification", SendEmailVerification)
            .WithName("SendEmailVerificationCode")
            .WithSummary("Email a code to verify your email address")
            .WithDescription("The new code replaces earlier ones. Code emails are rate-limited (`RateLimited`).")
            .Produces<VerificationCodeSentResponse>()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesAuthProblems();

        my.MapPost("/email-verification/confirm", VerifyEmail)
            .WithName("VerifyEmail")
            .WithSummary("Verify your email address with its code")
            .WithDescription("Then your bookings at every business you're a customer of show in your account.")
            .Produces<EmailVerifiedResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesAuthProblems();
    }

    // The slug parameters below aren't read: TenantRouteFilter resolves the tenant. They document the route in OpenAPI.
    private static async Task<IResult> BookAsGuest(string slug, GuestBookingRequest request, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var guest = request.Guest is { } details ? new GuestDetails(details.Name, details.Email, details.Phone) : null;
        var booked = await dispatcher.Send(new BookAsGuestCommand(request.ServiceId, request.StaffMemberId, request.StartUtc, guest), cancellationToken);

        return booked.ToHttpResult(appointment => TypedResults.Created($"/t/{slug}/appointments/{appointment.Id}", appointment));
    }

    private static async Task<IResult> Verify(
        string slug,
        Guid appointmentId,
        VerificationCodeRequest request,
        IDispatcher dispatcher,
        CancellationToken cancellationToken) =>
        (await dispatcher.Send(new VerifyAppointmentCommand(appointmentId, request.Code), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> ResendCode(string slug, Guid appointmentId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new ResendAppointmentCodeCommand(appointmentId), cancellationToken)).ToHttpResult(TypedResults.Ok);

    // A missing token is an empty one, which matches no booking.
    private static async Task<IResult> GetWithToken(string slug, Guid appointmentId, string? token, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetCustomerAppointmentQuery(appointmentId, token ?? string.Empty), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> CancelWithToken(
        string slug,
        Guid appointmentId,
        string? token,
        AppointmentChangeRequest? request,
        IDispatcher dispatcher,
        CancellationToken cancellationToken) =>
        (await dispatcher.Send(new CancelCustomerAppointmentCommand(appointmentId, token ?? string.Empty, request?.Version), cancellationToken))
            .ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> RescheduleWithToken(
        string slug,
        Guid appointmentId,
        string? token,
        RescheduleAppointmentRequest request,
        IDispatcher dispatcher,
        CancellationToken cancellationToken) =>
        (await dispatcher.Send(
            new RescheduleCustomerAppointmentCommand(appointmentId, token ?? string.Empty, request.StartUtc, request.StaffMemberId, request.Version),
            cancellationToken))
            .ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> BookAsCustomer(string slug, CustomerBookingRequest request, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var booked = await dispatcher.Send(new BookAsCustomerCommand(request.ServiceId, request.StaffMemberId, request.StartUtc), cancellationToken);

        return booked.ToHttpResult(appointment => TypedResults.Created($"/t/{slug}/my/appointments/{appointment.Id}", appointment));
    }

    private static async Task<IResult> ListMine(string slug, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListCustomerAppointmentsQuery(), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> GetMine(string slug, Guid appointmentId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetCustomerAppointmentQuery(appointmentId, ManageToken: null), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> CancelMine(
        string slug,
        Guid appointmentId,
        AppointmentChangeRequest? request,
        IDispatcher dispatcher,
        CancellationToken cancellationToken) =>
        (await dispatcher.Send(new CancelCustomerAppointmentCommand(appointmentId, ManageToken: null, request?.Version), cancellationToken))
            .ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> RescheduleMine(
        string slug,
        Guid appointmentId,
        RescheduleAppointmentRequest request,
        IDispatcher dispatcher,
        CancellationToken cancellationToken) =>
        (await dispatcher.Send(
            new RescheduleCustomerAppointmentCommand(appointmentId, ManageToken: null, request.StartUtc, request.StaffMemberId, request.Version),
            cancellationToken))
            .ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> SendEmailVerification(string slug, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new SendEmailVerificationCodeCommand(), cancellationToken)).ToHttpResult(TypedResults.Ok);

    private static async Task<IResult> VerifyEmail(string slug, VerificationCodeRequest request, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new VerifyEmailCommand(request.Code), cancellationToken)).ToHttpResult(TypedResults.Ok);
}
