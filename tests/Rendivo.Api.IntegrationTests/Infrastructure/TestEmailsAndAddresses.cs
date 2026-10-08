using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Rendivo.Infrastructure.Notifications;

namespace Rendivo.Api.IntegrationTests.Infrastructure;

/// <summary>Keeps every email the API sends, so tests can read codes and links.</summary>
public sealed partial class CapturedEmails : IEmailTransport
{
    private readonly ConcurrentQueue<OutgoingEmail> _sent = new();
    private readonly ConcurrentDictionary<string, bool> _failing = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<OutgoingEmail> To(string address) =>
        [.. _sent.Where(email => string.Equals(email.To, address, StringComparison.OrdinalIgnoreCase))];

    public OutgoingEmail LastTo(string address)
    {
        var emails = To(address);
        emails.ShouldNotBeEmpty($"No email was sent to {address}.");
        return emails[^1];
    }

    /// <summary>The code in the last email to <paramref name="address"/>; codes lead the subject.</summary>
    public string LastCodeTo(string address) => CodeIn(LastTo(address));

    public static string CodeIn(OutgoingEmail email) => LeadingCode().Match(email.Subject).Groups[1].Value;

    /// <summary>The manage token in a confirmation email's link.</summary>
    public static string ManageTokenIn(OutgoingEmail email) => Uri.UnescapeDataString(ManageToken().Match(email.TextBody).Groups[1].Value);

    /// <summary>Sending to <paramref name="address"/> fails from now on, like an unreachable mail server.</summary>
    public void FailFor(string address) => _failing[address] = true;

    /// <summary>Sending to <paramref name="address"/> works again.</summary>
    public void RecoverFor(string address) => _failing.TryRemove(address, out _);

    /// <summary>Waits for the background sender to send an email to <paramref name="address"/> (NTF-003).</summary>
    public async Task<OutgoingEmail> WaitForAsync(string address)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (To(address).Count == 0)
        {
            DateTime.UtcNow.ShouldBeLessThan(deadline, $"No email was sent to {address}.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        return LastTo(address);
    }

    public Task SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        if (_failing.ContainsKey(email.To))
        {
            throw new IOException("The mail server is unreachable.");
        }

        _sent.Enqueue(email);
        return Task.CompletedTask;
    }

    [GeneratedRegex(@"^(\d{6}) ")]
    private static partial Regex LeadingCode();

    [GeneratedRegex(@"token=([^\s&]+)")]
    private static partial Regex ManageToken();
}

/// <summary>
/// Sets each request's client IP address from the <see cref="Header"/> header, or to a random address, so tests
/// share no IP send limit unless they choose to (GST-010).
/// </summary>
internal sealed class TestClientAddress : IStartupFilter
{
    public const string Header = "X-Test-Client-Ip";

    public static string NewAddress() => new IPAddress(RandomNumberGenerator.GetBytes(16)).ToString();

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            context.Connection.RemoteIpAddress =
                context.Request.Headers.TryGetValue(Header, out var value) && IPAddress.TryParse(value, out var address)
                    ? address
                    : IPAddress.Parse(NewAddress());
            return nextMiddleware(context);
        });
        next(app);
    };
}
