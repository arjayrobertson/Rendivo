using System.Globalization;
using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rendivo.Application.Abstractions.Notifications;

namespace Rendivo.Infrastructure.Notifications;

/// <summary>
/// Sends notifications as branded emails: HTML with inline styles and the Rendivo logo, plus a plain-text copy.
/// Times are shown in the business's time zone. A failed send throws, and the outbox retries it (NTF-003).
/// </summary>
internal sealed class EmailNotificationSender(
    IEmailTransport transport,
    IOptions<EmailOptions> options,
    ILogger<EmailNotificationSender> logger)
{
    public const string LogoContentId = "logo@rendivo";

    private static readonly Lazy<byte[]> Logo = new(() =>
    {
        using var stream = typeof(EmailNotificationSender).Assembly.GetManifestResourceStream("rendivo-logo.png")
            ?? throw new InvalidOperationException("The email logo isn't embedded in the assembly.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    });

    /// <summary>NTF-001: the code, when it expires in the business's time, the booking, and the logo.</summary>
    public Task SendVerificationCodeAsync(VerificationCodeNotification notification, CancellationToken cancellationToken)
    {
        var business = notification.Business;
        var expires = Local(notification.ExpiresAtUtc, business);
        var what = notification.Booking is null ? "verify your email address" : "confirm your booking";
        var subject = $"{notification.Code} is your code to {what} at {business.Name}";
        var bookingHtml = notification.Booking is null ? string.Empty : BookingTable(notification.Booking, business) + PendingNote();
        var bookingText = notification.Booking is null
            ? string.Empty
            : Environment.NewLine + BookingText(notification.Booking, business) + Environment.NewLine
                + "We hold this time for you until the code expires." + Environment.NewLine;

        var html = $"""
            <p style="margin:0 0 12px;">Hi {Html(notification.Name)},</p>
            <p style="margin:0 0 12px;">Enter this code to {what} at {Html(business.Name)}:</p>
            <p style="margin:0 0 12px;font-size:32px;font-weight:700;letter-spacing:6px;color:{Colors.Teal};">{notification.Code}</p>
            <p style="margin:0 0 20px;">It expires at <strong>{Html(TimeOf(expires))}</strong> on {Html(DateOf(expires))} ({Html(business.TimeZoneId)} time).</p>
            {bookingHtml}
            <p style="margin:20px 0 0;color:{Colors.Muted};font-size:14px;">If you didn't ask for this code, you can ignore this email.</p>
            """;
        var text = $"""
            Hi {notification.Name},

            Enter this code to {what} at {business.Name}:

                {notification.Code}

            It expires at {TimeOf(expires)} on {DateOf(expires)} ({business.TimeZoneId} time).
            {bookingText}
            If you didn't ask for this code, you can ignore this email.
            """;

        return SendAsync(notification.To, subject, html, text, business, cancellationToken);
    }

    /// <summary>NTF-004: the booking, and its manage link (GST-012).</summary>
    public Task SendBookingConfirmedAsync(BookingConfirmedNotification notification, CancellationToken cancellationToken)
    {
        var business = notification.Business;
        var start = Local(notification.Booking.StartUtc, business);
        var link = ManageLink(notification);
        var subject = $"Booked: {notification.Booking.ServiceName} at {business.Name} on {DateOf(start)}";

        var html = $"""
            <p style="margin:0 0 12px;">Hi {Html(notification.Name)},</p>
            <p style="margin:0 0 20px;">Your booking at {Html(business.Name)} is confirmed.</p>
            {BookingTable(notification.Booking, business)}
            <p style="margin:24px 0 12px;">
              <a href="{Html(link)}" style="display:inline-block;padding:12px 20px;border-radius:8px;background:{Colors.CoralDeep};color:#FFFFFF;font-weight:600;text-decoration:none;">Manage your booking</a>
            </p>
            <p style="margin:0;color:{Colors.Muted};font-size:14px;">Use this link to see, reschedule, or cancel your booking. Anyone with it can change your booking, so keep it to yourself.</p>
            """;
        var text = $"""
            Hi {notification.Name},

            Your booking at {business.Name} is confirmed.

            {BookingText(notification.Booking, business)}
            See, reschedule, or cancel your booking: {link}
            Anyone with this link can change your booking, so keep it to yourself.
            """;

        return SendAsync(notification.To, subject, html, text, business, cancellationToken);
    }

    /// <summary>NTF-002: the booking, and how to change it.</summary>
    public Task SendAppointmentReminderAsync(AppointmentReminderNotification notification, CancellationToken cancellationToken)
    {
        var business = notification.Business;
        var start = Local(notification.Booking.StartUtc, business);
        var subject = $"Reminder: {notification.Booking.ServiceName} at {business.Name}, {DateOf(start)} at {TimeOf(start)}";
        var change = notification.HasManageLink
            ? "To reschedule or cancel, use the link in your booking confirmation email."
            : $"To reschedule or cancel, contact {business.Name}.";

        var html = $"""
            <p style="margin:0 0 12px;">Hi {Html(notification.Name)},</p>
            <p style="margin:0 0 20px;">This is a reminder of your booking at {Html(business.Name)}.</p>
            {BookingTable(notification.Booking, business)}
            <p style="margin:20px 0 0;color:{Colors.Muted};font-size:14px;">{Html(change)}</p>
            """;
        var text = $"""
            Hi {notification.Name},

            This is a reminder of your booking at {business.Name}.

            {BookingText(notification.Booking, business)}
            {change}
            """;

        return SendAsync(notification.To, subject, html, text, business, cancellationToken);
    }

    private static string BookingTable(BookingDetails booking, BusinessDetails business)
    {
        var start = Local(booking.StartUtc, business);
        var end = Local(booking.EndUtc, business);
        var cell = $"padding:8px 0;border-bottom:1px solid {Colors.Mint};";
        return $"""
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="border-collapse:collapse;font-size:15px;">
              <tr><td style="{cell}color:{Colors.Muted};width:30%;">Service</td><td style="{cell}">{Html(booking.ServiceName)}</td></tr>
              <tr><td style="{cell}color:{Colors.Muted};">With</td><td style="{cell}">{Html(booking.StaffName)}</td></tr>
              <tr><td style="{cell}color:{Colors.Muted};">When</td><td style="{cell}">{Html(DateOf(start))}, {Html(TimeOf(start))} to {Html(TimeOf(end))}</td></tr>
              <tr><td style="{cell}color:{Colors.Muted};">Price</td><td style="{cell}">{Html(Price(booking.Price))}</td></tr>
            </table>
            """;
    }

    private static string PendingNote() =>
        """<p style="margin:16px 0 0;">We hold this time for you until the code expires.</p>""";

    private static string BookingText(BookingDetails booking, BusinessDetails business)
    {
        var start = Local(booking.StartUtc, business);
        var end = Local(booking.EndUtc, business);
        return $"""
            Service: {booking.ServiceName}
            With:    {booking.StaffName}
            When:    {DateOf(start)}, {TimeOf(start)} to {TimeOf(end)}
            Price:   {Price(booking.Price)}

            """;
    }

    private static DateTime Local(DateTime utc, BusinessDetails business) =>
        TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.FindSystemTimeZoneById(business.TimeZoneId));

    private static string DateOf(DateTime local) => local.ToString("dddd, d MMMM yyyy", CultureInfo.InvariantCulture);

    private static string TimeOf(DateTime local) => local.ToString("h:mm tt", CultureInfo.InvariantCulture);

    private static string Price(decimal price) => "PHP " + price.ToString("N2", CultureInfo.InvariantCulture);

    private static string Html(string value) => WebUtility.HtmlEncode(value);

    private static string Layout(string content, BusinessDetails business) => $"""
        <!doctype html>
        <html lang="en">
        <head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"></head>
        <body style="margin:0;padding:0;background:{Colors.Linen};">
          <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:{Colors.Linen};padding:24px 12px;">
            <tr><td align="center">
              <table role="presentation" width="560" cellpadding="0" cellspacing="0" style="max-width:560px;width:100%;background:#FFFFFF;border:1px solid {Colors.Mint};border-radius:12px;font-family:'Segoe UI',Helvetica,Arial,sans-serif;color:{Colors.Ink};">
                <tr><td style="padding:28px 32px 8px;"><img src="cid:{LogoContentId}" width="168" height="40" alt="Rendivo" style="display:block;border:0;"></td></tr>
                <tr><td style="padding:12px 32px 28px;font-size:16px;line-height:1.5;">{content}</td></tr>
                <tr><td style="padding:16px 32px;background:{Colors.Mint};border-radius:0 0 12px 12px;font-size:12px;color:{Colors.Ink};">Sent by Rendivo for {Html(business.Name)}. Rendivo — booked for you.</td></tr>
              </table>
            </td></tr>
          </table>
        </body>
        </html>
        """;

    private string ManageLink(BookingConfirmedNotification notification) => options.Value.ManageAppointmentUrl
        .Replace("{slug}", Uri.EscapeDataString(notification.Business.Slug), StringComparison.Ordinal)
        .Replace("{appointmentId}", notification.Booking.AppointmentId.ToString(), StringComparison.Ordinal)
        .Replace("{token}", Uri.EscapeDataString(notification.ManageToken), StringComparison.Ordinal);

    private async Task SendAsync(string to, string subject, string html, string text, BusinessDetails business, CancellationToken cancellationToken)
    {
        var email = new OutgoingEmail(
            to, subject, Layout(html, business), text, [new InlineImage(LogoContentId, "rendivo-logo.png", "image/png", Logo.Value)]);
        try
        {
            await transport.SendAsync(email, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && options.Value.LogBodies)
        {
            // In development, the code or link is at hand even without a mail server. The outbox retries the send.
            logger.LogInformation("Couldn't send the email \"{Subject}\" to {To}; it will be retried. Its text:\n{Body}", subject, to, text);
            throw;
        }
    }

    /// <summary>The brand kit's colors (assets/brand), and a softer ink for secondary text.</summary>
    private static class Colors
    {
        public const string Teal = "#0F6E6A";
        public const string CoralDeep = "#C4411F";
        public const string Mint = "#DDF1ED";
        public const string Ink = "#12302F";
        public const string Linen = "#FBF8F3";
        public const string Muted = "#4A6362";
    }
}
