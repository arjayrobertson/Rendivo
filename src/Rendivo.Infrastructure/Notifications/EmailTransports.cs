using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Rendivo.Infrastructure.Notifications;

/// <summary>Sends through an SMTP server, such as Mailpit locally.</summary>
internal sealed class SmtpEmailTransport(IOptions<EmailOptions> options) : IEmailTransport
{
    public async Task SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var body = new BodyBuilder { HtmlBody = email.HtmlBody, TextBody = email.TextBody };
        foreach (var image in email.InlineImages)
        {
            var resource = body.LinkedResources.Add(image.FileName, image.Content, ContentType.Parse(image.MediaType));
            resource.ContentId = image.ContentId;
        }

        using var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(settings.From));
        message.To.Add(MailboxAddress.Parse(email.To));
        message.Subject = email.Subject;
        message.Body = body.ToMessageBody();

        // The request waits for the send until the Phase 2 outbox (NTF-003), so don't let a slow server hold it long.
        using var client = new SmtpClient { Timeout = (int)TimeSpan.FromSeconds(10).TotalMilliseconds };

        // Registered only when Email:SmtpHost is set.
        await client.ConnectAsync(settings.SmtpHost!, settings.SmtpPort, SecureSocketOptions.StartTlsWhenAvailable, cancellationToken);
        if (!string.IsNullOrEmpty(settings.SmtpUserName))
        {
            await client.AuthenticateAsync(settings.SmtpUserName, settings.SmtpPassword ?? string.Empty, cancellationToken);
        }

        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(quit: true, cancellationToken);
    }
}

/// <summary>Logs emails instead of sending them, when no SMTP server is configured.</summary>
internal sealed class LogEmailTransport(IOptions<EmailOptions> options, ILogger<LogEmailTransport> logger) : IEmailTransport
{
    public Task SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        if (options.Value.LogBodies)
        {
            logger.LogInformation(
                "No SMTP server is configured (Email:SmtpHost). Email to {To}, \"{Subject}\":\n{Body}", email.To, email.Subject, email.TextBody);
        }
        else
        {
            logger.LogWarning("No SMTP server is configured (Email:SmtpHost); the email to {To}, \"{Subject}\", wasn't sent.", email.To, email.Subject);
        }

        return Task.CompletedTask;
    }
}
