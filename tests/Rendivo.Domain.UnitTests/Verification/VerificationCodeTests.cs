using Rendivo.Domain.Users;
using Rendivo.Domain.Verification;

namespace Rendivo.Domain.UnitTests.Verification;

[Trait("Rule", "GST-008")]
public class VerificationCodeTests
{
    private static readonly DateTime Now = new(2026, 10, 7, 1, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_code_is_six_digits_stored_only_as_a_salted_hash()
    {
        var (first, firstCode) = Issue();
        var (second, _) = VerificationCode.ForAppointment(Guid.NewGuid(), Email(), Guid.NewGuid(), null, Now);

        firstCode.ShouldMatch(@"^\d{6}$");
        first.CodeHash.Length.ShouldBe(64);
        first.CodeHash.ShouldNotContain(firstCode);
        first.ExpiresAtUtc.ShouldBe(Now.AddMinutes(10));
        // Even the same code hashes differently for another record.
        second.CodeHash.ShouldNotBe(first.CodeHash);
    }

    [Fact]
    public void The_right_code_works_once()
    {
        var (code, plain) = Issue();

        code.Use($" {plain[..3]} {plain[3..]} ", Now.AddMinutes(1)).IsSuccess.ShouldBeTrue();
        code.Use(plain, Now.AddMinutes(2)).Error.ShouldBe(VerificationErrors.CodeInvalid);
        code.ConsumedAtUtc.ShouldBe(Now.AddMinutes(1));
    }

    [Fact]
    public void A_code_stops_working_after_five_wrong_attempts()
    {
        var (code, plain) = Issue();
        var wrong = plain == "000000" ? "111111" : "000000";

        var errors = Enumerable.Range(0, 5).Select(_ => code.Use(wrong, Now).Error!.Code).ToList();

        errors.ShouldBe(["Verification.CodeInvalid", "Verification.CodeInvalid", "Verification.CodeInvalid", "Verification.CodeInvalid", "Verification.TooManyAttempts"]);
        code.Use(plain, Now).Error.ShouldBe(VerificationErrors.TooManyAttempts);
        code.FailedAttempts.ShouldBe(5);
    }

    [Fact]
    public void A_code_expires_after_ten_minutes_and_late_attempts_dont_count()
    {
        var (code, plain) = Issue();

        code.Use(plain, Now.AddMinutes(10)).Error.ShouldBe(VerificationErrors.CodeExpired);
        code.Use("000000", Now.AddMinutes(10)).Error.ShouldBe(VerificationErrors.CodeExpired);
        code.FailedAttempts.ShouldBe(0);
    }

    [Fact]
    [Trait("Rule", "AUTH-013")]
    public void An_account_code_names_the_account_not_a_booking()
    {
        var userId = Guid.NewGuid();

        var (code, _) = VerificationCode.ForAccount(Guid.NewGuid(), Email(), userId, "203.0.113.7", Now);

        code.UserId.ShouldBe(userId);
        code.AppointmentId.ShouldBeNull();
        code.RequestedFromIp.ShouldBe("203.0.113.7");
    }

    private static (VerificationCode Code, string PlainCode) Issue() =>
        VerificationCode.ForAppointment(Guid.NewGuid(), Email(), Guid.NewGuid(), null, Now);

    private static EmailAddress Email() => EmailAddress.Create("guest@example.com");
}
