using FluentValidation.TestHelper;
using Rendivo.Application.Catalog;
using Rendivo.Application.Common;
using Rendivo.Application.Staff;
using Rendivo.Application.UnitTests.Fakes;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.UnitTests.Staff;

public class StaffAccessTests
{
    private static readonly Guid TenantId = Guid.NewGuid();

    [Fact]
    [Trait("Rule", "AUTH-005")]
    public void Owners_manage_every_schedule_and_staff_only_their_own()
    {
        var userId = Guid.NewGuid();
        var own = StaffMember.Create(TenantId, "Own", DateTime.UtcNow);
        own.LinkAccount(userId);
        var colleague = StaffMember.Create(TenantId, "Colleague", DateTime.UtcNow);

        new FakeCurrentUser(Guid.NewGuid(), TenantRole.Owner).CanManageScheduleOf(colleague).ShouldBeTrue();
        new FakeCurrentUser(userId, TenantRole.Staff).CanManageScheduleOf(own).ShouldBeTrue();
        new FakeCurrentUser(userId, TenantRole.Staff).CanManageScheduleOf(colleague).ShouldBeFalse();
    }

    [Fact]
    [Trait("Rule", "AUTH-005")]
    public void The_role_and_the_record_must_both_match()
    {
        var userId = Guid.NewGuid();
        var own = StaffMember.Create(TenantId, "Own", DateTime.UtcNow);
        own.LinkAccount(userId);

        // A linked account acting with another role, such as a customer token, gets no access to the schedule.
        new FakeCurrentUser(userId, TenantRole.Customer).CanManageScheduleOf(own).ShouldBeFalse();
        new FakeCurrentUser(userId, role: null).CanManageScheduleOf(own).ShouldBeFalse();
    }
}

public class InvitationCodeTests
{
    [Fact]
    [Trait("Rule", "AUTH-011")]
    public void Codes_are_long_random_and_stored_only_as_a_hash()
    {
        var (code, hash) = SecretTokens.Create();
        var (otherCode, _) = SecretTokens.Create();

        code.Length.ShouldBe(43); // 256 bits, base64url
        code.ShouldNotBe(otherCode);
        hash.Length.ShouldBe(64);
        hash.ShouldNotContain(code);
        SecretTokens.Hash($" {code} ").ShouldBe(hash);
    }
}

public class StaffValidatorTests
{
    [Fact]
    [Trait("Rule", "SVC-001")]
    public void Service_values_follow_SVC_001()
    {
        var validator = new CreateServiceCommandValidator();

        validator.TestValidate(new CreateServiceCommand("Cleaning", 30, 0, 0m)).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(new CreateServiceCommand("Cleaning", 720, 240, 1_000_000m)).ShouldNotHaveAnyValidationErrors();

        var invalid = validator.TestValidate(new CreateServiceCommand("", 721, 241, 0.001m));
        invalid.ShouldHaveValidationErrorFor(command => command.Name);
        invalid.ShouldHaveValidationErrorFor(command => command.DurationMinutes);
        invalid.ShouldHaveValidationErrorFor(command => command.BufferMinutes);
        invalid.ShouldHaveValidationErrorFor(command => command.Price).WithErrorMessage("Use at most two decimal places.");
    }

    [Fact]
    [Trait("Rule", "SCH-002")]
    [Trait("Rule", "SCH-003")]
    public void Working_hours_ranges_follow_SCH_002_and_SCH_003()
    {
        var validator = new SetWorkingHoursCommandValidator();
        var staffMemberId = Guid.NewGuid();

        validator.TestValidate(new SetWorkingHoursCommand(staffMemberId,
        [
            new WorkingHoursRangeInput(DayOfWeek.Monday, "09:00", "12:00"),
            new WorkingHoursRangeInput(DayOfWeek.Monday, "12:00", "17:00"),
        ])).ShouldNotHaveAnyValidationErrors();

        validator.TestValidate(new SetWorkingHoursCommand(staffMemberId,
        [
            new WorkingHoursRangeInput(DayOfWeek.Monday, "09:00", "12:00"),
            new WorkingHoursRangeInput(DayOfWeek.Monday, "11:00", "17:00"),
        ])).ShouldHaveValidationErrorFor(command => command.Ranges).WithErrorMessage("Ranges on the same day must not overlap.");

        validator.TestValidate(new SetWorkingHoursCommand(staffMemberId,
        [
            new WorkingHoursRangeInput(DayOfWeek.Monday, "17:00", "09:00"),
            new WorkingHoursRangeInput(DayOfWeek.Tuesday, "24:00", "25:00"),
        ])).ShouldHaveValidationErrorFor("Ranges[0].End");
    }

    [Fact]
    public void Time_off_is_UTC_and_ends_after_it_starts()
    {
        var validator = new AddTimeOffCommandValidator();
        var start = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        validator.TestValidate(new AddTimeOffCommand(Guid.NewGuid(), start, start.AddDays(2), "Leave")).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(new AddTimeOffCommand(Guid.NewGuid(), start, start, null)).ShouldHaveValidationErrorFor(command => command.EndUtc);
        validator.TestValidate(new AddTimeOffCommand(Guid.NewGuid(), DateTime.SpecifyKind(start, DateTimeKind.Unspecified), start.AddDays(1), null))
            .ShouldHaveValidationErrorFor(command => command.StartUtc);
        validator.TestValidate(new AddTimeOffCommand(Guid.NewGuid(), start, start.AddDays(1), new string('r', 201)))
            .ShouldHaveValidationErrorFor(command => command.Reason);
    }
}
