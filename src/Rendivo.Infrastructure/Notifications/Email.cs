namespace Rendivo.Infrastructure.Notifications;

/// <summary>An email ready to send.</summary>
public sealed record OutgoingEmail(string To, string Subject, string HtmlBody, string TextBody, IReadOnlyList<InlineImage> InlineImages);

/// <summary>An image the HTML body shows with <c>cid:{ContentId}</c>.</summary>
public sealed record InlineImage(string ContentId, string FileName, string MediaType, byte[] Content);

/// <summary>Delivers emails. Tests replace it to read what was sent.</summary>
public interface IEmailTransport
{
    Task SendAsync(OutgoingEmail email, CancellationToken cancellationToken);
}

/// <summary>The <c>Email</c> configuration section.</summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>The sender, such as <c>Rendivo &lt;no-reply@example.com&gt;</c>.</summary>
    public string From { get; set; } = "Rendivo <no-reply@rendivo.local>";

    /// <summary>The SMTP server, such as Mailpit in development. Without one, emails are only logged.</summary>
    public string? SmtpHost { get; set; }

    public int SmtpPort { get; set; } = 25;

    public string? SmtpUserName { get; set; }

    public string? SmtpPassword { get; set; }

    /// <summary>
    /// Whether emails logged for lack of an SMTP server include their text, codes and links included. For
    /// development only.
    /// </summary>
    public bool LogBodies { get; set; }

    /// <summary>
    /// The address of a booking's manage link (GST-012), with <c>{slug}</c>, <c>{appointmentId}</c>, and <c>{token}</c>
    /// filled in. Until there's a client app, it points at the API's own endpoint.
    /// </summary>
    public string ManageAppointmentUrl { get; set; } = "http://localhost:5005/t/{slug}/appointments/{appointmentId}?token={token}";
}
