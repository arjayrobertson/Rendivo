using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Requests;
using Rendivo.Domain.Common;
using Rendivo.Domain.Users;
using Rendivo.Domain.Verification;

namespace Rendivo.Application.Verification;

/// <summary>Issues verification codes within the send limits (GST-010).</summary>
internal sealed class VerificationCodeIssuer(IBookingLocks locks, IVerificationCodeRepository codes, IClientAddress client)
{
    /// <summary>
    /// Adds a code for the current transaction to save, unless <see cref="VerificationCode.MaxSendsPerEmail"/> codes
    /// were sent to <paramref name="email"/>, or <see cref="VerificationCode.MaxSendsPerIpAddress"/> requested from
    /// this client's IP address, in the last <see cref="VerificationCode.SendWindow"/>. The counts are made under locks,
    /// so simultaneous requests can't exceed them (CON-007). Returns the code to email.
    /// </summary>
    /// <param name="create">Creates the code, given the client's IP address.</param>
    public async Task<Result<(VerificationCode Code, string PlainCode)>> IssueAsync(
        EmailAddress email,
        Func<string?, (VerificationCode Code, string PlainCode)> create,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var ipAddress = client.IpAddress is { Length: > 0 and <= VerificationCode.IpAddressMaxLength } address ? address : null;
        await locks.LockCodeSendsAsync(email, ipAddress, cancellationToken);

        var (toEmail, fromIpAddress) = await codes.CountSentSinceAsync(email, ipAddress, nowUtc - VerificationCode.SendWindow, cancellationToken);
        if (toEmail >= VerificationCode.MaxSendsPerEmail || (ipAddress is not null && fromIpAddress >= VerificationCode.MaxSendsPerIpAddress))
        {
            return VerificationErrors.RateLimited;
        }

        var issued = create(ipAddress);
        codes.Add(issued.Code);
        return issued;
    }
}
