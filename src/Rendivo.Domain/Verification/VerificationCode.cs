using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Rendivo.Domain.Common;
using Rendivo.Domain.Users;

namespace Rendivo.Domain.Verification;

/// <summary>
/// A one-time code emailed to prove that someone receives mail at an address: for a pending booking (GST-007), or
/// for an account (AUTH-013). Only a hash of the code is stored (GST-008).
/// </summary>
public sealed class VerificationCode : Entity, ITenantOwned
{
    /// <summary>Digits in a code (§ 9).</summary>
    public const int Length = 6;

    // 000000 to 999999.
    private const int CodeCount = 1_000_000;

    /// <summary>Wrong attempts after which a code stops working (§ 9).</summary>
    public const int MaxFailedAttempts = 5;

    /// <summary>Codes sent to one email address within <see cref="SendWindow"/>, at any business (§ 9, GST-010).</summary>
    public const int MaxSendsPerEmail = 3;

    /// <summary>Codes requested from one IP address within <see cref="SendWindow"/>, at any business (§ 9, GST-010).</summary>
    public const int MaxSendsPerIpAddress = 10;

    /// <summary>Long enough for any IPv6 address in text form.</summary>
    public const int IpAddressMaxLength = 45;

    /// <summary>How long a code works (§ 9). It's shorter than <see cref="Booking.Appointment.PendingLifetime"/>.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>The period the send limits count over (§ 9, GST-010).</summary>
    public static readonly TimeSpan SendWindow = TimeSpan.FromMinutes(15);

    private VerificationCode(
        Guid id,
        Guid tenantId,
        EmailAddress email,
        Guid? appointmentId,
        Guid? userId,
        string? requestedFromIp,
        DateTime createdAtUtc)
        : base(id)
    {
        TenantId = tenantId;
        Email = email;
        AppointmentId = appointmentId;
        UserId = userId;
        RequestedFromIp = requestedFromIp;
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = createdAtUtc + Lifetime;
        CodeHash = string.Empty;
    }

    // For EF Core.
    private VerificationCode()
    {
        Email = null!;
        CodeHash = null!;
    }

    /// <summary>The business that sent the code.</summary>
    public Guid TenantId { get; private set; }

    /// <summary>Where the code was sent.</summary>
    public EmailAddress Email { get; private set; }

    /// <summary>The pending booking the code confirms, or null for an account's code.</summary>
    public Guid? AppointmentId { get; private set; }

    /// <summary>The account whose email the code verifies, or null for a booking's code.</summary>
    public Guid? UserId { get; private set; }

    /// <summary>A salted SHA-256 hash of the code (GST-008).</summary>
    public string CodeHash { get; private set; }

    /// <summary>The IP address the code was requested from, if known, for the send limit (GST-010).</summary>
    public string? RequestedFromIp { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime ExpiresAtUtc { get; private set; }

    public int FailedAttempts { get; private set; }

    /// <summary>When the code was used, or null if it hasn't been. A code works once (GST-008).</summary>
    public DateTime? ConsumedAtUtc { get; private set; }

    /// <summary>Changes with every save, so two simultaneous attempts can't both use the code.</summary>
    public byte[] RowVersion { get; private set; } = [];

    /// <summary>A code that confirms a pending booking (GST-002). Returns the code to email; it isn't stored.</summary>
    public static (VerificationCode Code, string PlainCode) ForAppointment(
        Guid tenantId,
        EmailAddress email,
        Guid appointmentId,
        string? requestedFromIp,
        DateTime nowUtc) =>
        Issue(new VerificationCode(NewId(), tenantId, email, appointmentId, null, requestedFromIp, nowUtc));

    /// <summary>A code that verifies an account's email (AUTH-013). Returns the code to email; it isn't stored.</summary>
    public static (VerificationCode Code, string PlainCode) ForAccount(
        Guid tenantId,
        EmailAddress email,
        Guid userId,
        string? requestedFromIp,
        DateTime nowUtc) =>
        Issue(new VerificationCode(NewId(), tenantId, email, null, userId, requestedFromIp, nowUtc));

    /// <summary>
    /// Uses the code. A wrong code counts as a failed attempt, and the code stops working after
    /// <see cref="MaxFailedAttempts"/> of them (GST-008); save the change either way.
    /// </summary>
    public Result Use(string code, DateTime nowUtc)
    {
        if (ConsumedAtUtc is not null)
        {
            return Result.Failure(VerificationErrors.CodeInvalid);
        }

        if (FailedAttempts >= MaxFailedAttempts)
        {
            return Result.Failure(VerificationErrors.TooManyAttempts);
        }

        if (nowUtc >= ExpiresAtUtc)
        {
            return Result.Failure(VerificationErrors.CodeExpired);
        }

        var given = Encoding.UTF8.GetBytes(HashOf(Id, Normalize(code)));
        if (!CryptographicOperations.FixedTimeEquals(given, Encoding.UTF8.GetBytes(CodeHash)))
        {
            FailedAttempts++;
            return Result.Failure(FailedAttempts >= MaxFailedAttempts ? VerificationErrors.TooManyAttempts : VerificationErrors.CodeInvalid);
        }

        ConsumedAtUtc = nowUtc;
        return Result.Success();
    }

    private static (VerificationCode Code, string PlainCode) Issue(VerificationCode verificationCode)
    {
        var code = RandomNumberGenerator.GetInt32(CodeCount).ToString($"D{Length}", CultureInfo.InvariantCulture);
        verificationCode.CodeHash = HashOf(verificationCode.Id, code);

        return (verificationCode, code);
    }

    // People type codes with spaces, or copy them with stray whitespace.
    private static string Normalize(string code) => string.Concat(code.Where(character => !char.IsWhiteSpace(character)));

    // Salted with the code's ID, so equal codes have different hashes. A six-digit code can't be protected by
    // hashing alone; its short life and the attempt limit protect it.
    private static string HashOf(Guid id, string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{id:N}:{code}")));
}
