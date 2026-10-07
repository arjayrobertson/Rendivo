using Rendivo.Domain.Common;

namespace Rendivo.Domain.Verification;

/// <summary>Email verification error codes from docs/specification.md § 8.</summary>
public static class VerificationErrors
{
    public static readonly Error CodeInvalid = Error.RuleViolation(
        "Verification.CodeInvalid", "That code isn't right. Please try again.");

    public static readonly Error CodeExpired = Error.RuleViolation(
        "Verification.CodeExpired", "That code has expired. We can send a new one.");

    public static readonly Error TooManyAttempts = Error.TooManyRequests(
        "Verification.TooManyAttempts", "Too many attempts. Please request a new code.");

    /// <summary>Too many codes were sent to the email address, or requested from the IP address (GST-010).</summary>
    public static readonly Error RateLimited = Error.TooManyRequests(
        "RateLimited", "Please wait a moment and try again.");
}
