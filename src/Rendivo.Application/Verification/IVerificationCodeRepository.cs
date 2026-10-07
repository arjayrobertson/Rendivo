using Rendivo.Domain.Users;
using Rendivo.Domain.Verification;

namespace Rendivo.Application.Verification;

/// <summary>The current tenant's verification codes, and the send counts across tenants.</summary>
public interface IVerificationCodeRepository
{
    /// <summary>The newest code for a booking. A new code replaces earlier ones.</summary>
    Task<VerificationCode?> GetLatestForAppointmentAsync(Guid appointmentId, CancellationToken cancellationToken);

    /// <summary>The newest code for an account's email, sent by the current business.</summary>
    Task<VerificationCode?> GetLatestForAccountAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// How many codes were sent to <paramref name="email"/>, and requested from <paramref name="ipAddress"/>, since
    /// <paramref name="sinceUtc"/>, by any business (GST-010). This count deliberately crosses tenants.
    /// </summary>
    Task<(int ToEmail, int FromIpAddress)> CountSentSinceAsync(
        EmailAddress email,
        string? ipAddress,
        DateTime sinceUtc,
        CancellationToken cancellationToken);

    void Add(VerificationCode code);
}
