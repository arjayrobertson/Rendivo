using Rendivo.Domain.Common;

namespace Rendivo.Domain.Booking;

/// <summary>Booking error codes from docs/specification.md § 8, shared by availability and booking.</summary>
public static class BookingErrors
{
    /// <summary>The staff member doesn't offer the service, or either is inactive (BKG-004).</summary>
    public static readonly Error ServiceNotOffered = Error.RuleViolation(
        "Booking.ServiceNotOffered", "This service isn't available with that staff member.");

    public static readonly Error SlotUnavailable = Error.Conflict(
        "Booking.SlotUnavailable", "That time was just booked. Please pick another.");

    public static readonly Error OutsideWorkingHours = Error.RuleViolation(
        "Booking.OutsideWorkingHours", "That time isn't available.");

    public static readonly Error StaffUnavailable = Error.RuleViolation(
        "Booking.StaffUnavailable", "That staff member is away at that time.");

    public static readonly Error InvalidSlot = Error.RuleViolation(
        "Booking.InvalidSlot", "Please choose one of the available times.");

    public static Error LeadTimeNotMet(TimeSpan leadTime) => Error.RuleViolation(
        "Booking.LeadTimeNotMet", $"Bookings must be made at least {Durations.Describe(leadTime)} ahead.");

    /// <summary>The guest already has the most active bookings a guest may hold on that local date (GST-003, GST-005).</summary>
    public static readonly Error RegistrationRequired = Error.RuleViolation(
        "Booking.RegistrationRequired", "Create a free account to make more bookings on this day.");

    /// <summary>The business allows no guest bookings (GST-004).</summary>
    public static readonly Error GuestBookingDisabled = Error.RuleViolation(
        "Booking.GuestBookingDisabled", "Please sign in or create an account to book.");

    /// <summary>A pending booking's email wasn't verified before it expired (GST-009).</summary>
    public static readonly Error PendingExpired = Error.Gone(
        "Booking.PendingExpired", "This booking expired. Please book again.");

    public static Error OutsideBookingWindow(TimeSpan bookingWindow) => Error.RuleViolation(
        "Booking.OutsideBookingWindow", $"Bookings can be made up to {Durations.Describe(bookingWindow)} ahead.");
}

/// <summary>Appointment error codes from docs/specification.md § 8.</summary>
public static class AppointmentErrors
{
    public static readonly Error NotFound = Error.NotFound(
        "Appointment.NotFound", "We couldn't find this appointment.");

    public static readonly Error InvalidStatusTransition = Error.Conflict(
        "Appointment.InvalidStatusTransition", "This appointment can't be changed that way.");

    public static readonly Error ConcurrencyConflict = Error.Conflict(
        "Appointment.ConcurrencyConflict", "This appointment was just updated. Please reload.");
}
