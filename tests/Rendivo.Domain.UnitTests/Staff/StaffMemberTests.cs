using Rendivo.Domain.Staff;

namespace Rendivo.Domain.UnitTests.Staff;

public class StaffMemberTests
{
    private static readonly DateTime Now = new(2026, 10, 7, 1, 0, 0, DateTimeKind.Utc);
    private static readonly Guid TenantId = Guid.NewGuid();

    [Fact]
    [Trait("Rule", "SVC-005")]
    public void A_new_staff_member_is_active_without_an_account()
    {
        var staffMember = StaffMember.Create(TenantId, " Dr. Santos ", Now);

        staffMember.DisplayName.ShouldBe("Dr. Santos");
        staffMember.IsActive.ShouldBeTrue();
        staffMember.UserId.ShouldBeNull();
        staffMember.Services.ShouldBeEmpty();
        staffMember.WorkingHours.ShouldBeEmpty();
    }

    [Fact]
    [Trait("Rule", "SVC-006")]
    public void Assigning_services_replaces_the_set_and_counts_each_once()
    {
        var staffMember = StaffMember.Create(TenantId, "Dr. Santos", Now);
        Guid cleaning = Guid.NewGuid(), whitening = Guid.NewGuid(), braces = Guid.NewGuid();

        staffMember.AssignServices([cleaning, whitening, cleaning]);
        staffMember.Services.Select(assignment => assignment.ServiceId).ShouldBe([cleaning, whitening], ignoreOrder: true);

        staffMember.AssignServices([whitening, braces]);
        staffMember.Services.Select(assignment => assignment.ServiceId).ShouldBe([whitening, braces], ignoreOrder: true);
        staffMember.Services.ShouldAllBe(assignment => assignment.TenantId == TenantId && assignment.StaffMemberId == staffMember.Id);
    }

    [Fact]
    [Trait("Rule", "SCH-001")]
    [Trait("Rule", "SCH-002")]
    public void Working_hours_may_have_several_ranges_a_day()
    {
        var staffMember = StaffMember.Create(TenantId, "Dr. Santos", Now);

        staffMember.SetWorkingHours(
        [
            new WorkingHoursRange(DayOfWeek.Monday, new TimeOnly(13, 0), new TimeOnly(17, 0)),
            new WorkingHoursRange(DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(13, 0)),
        ]);

        staffMember.WorkingHours.Select(hours => hours.ToRange()).ShouldBe(
        [
            new WorkingHoursRange(DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(13, 0)),
            new WorkingHoursRange(DayOfWeek.Monday, new TimeOnly(13, 0), new TimeOnly(17, 0)),
        ]);
    }

    [Fact]
    [Trait("Rule", "SCH-002")]
    public void Overlapping_ranges_on_the_same_day_are_rejected()
    {
        var staffMember = StaffMember.Create(TenantId, "Dr. Santos", Now);

        Should.Throw<ArgumentException>(() => staffMember.SetWorkingHours(
        [
            new WorkingHoursRange(DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(13, 0)),
            new WorkingHoursRange(DayOfWeek.Monday, new TimeOnly(12, 59), new TimeOnly(17, 0)),
        ]));
        Should.NotThrow(() => staffMember.SetWorkingHours(
        [
            new WorkingHoursRange(DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(17, 0)),
            new WorkingHoursRange(DayOfWeek.Tuesday, new TimeOnly(9, 0), new TimeOnly(17, 0)),
        ]));
    }

    [Fact]
    public void Setting_working_hours_replaces_the_week()
    {
        var staffMember = StaffMember.Create(TenantId, "Dr. Santos", Now);
        staffMember.SetWorkingHours([new WorkingHoursRange(DayOfWeek.Friday, new TimeOnly(8, 0), new TimeOnly(12, 0))]);

        staffMember.SetWorkingHours([]);

        staffMember.WorkingHours.ShouldBeEmpty();
    }

    [Fact]
    [Trait("Rule", "AUTH-011")]
    public void An_account_is_linked_once()
    {
        var staffMember = StaffMember.Create(TenantId, "Dr. Santos", Now);
        var userId = Guid.NewGuid();

        staffMember.LinkAccount(userId);

        staffMember.UserId.ShouldBe(userId);
        Should.Throw<InvalidOperationException>(() => staffMember.LinkAccount(Guid.NewGuid()));
    }
}

public class WorkingHoursRangeTests
{
    [Theory]
    [Trait("Rule", "SCH-003")]
    [InlineData(9, 0, 9, 0)]
    [InlineData(22, 0, 2, 0)]
    public void A_range_must_end_after_it_starts_on_the_same_day(int startHour, int startMinute, int endHour, int endMinute)
    {
        Should.Throw<ArgumentException>(
            () => new WorkingHoursRange(DayOfWeek.Monday, new TimeOnly(startHour, startMinute), new TimeOnly(endHour, endMinute)));
    }

    [Fact]
    public void Ranges_start_and_end_at_whole_minutes()
    {
        Should.Throw<ArgumentException>(() => new WorkingHoursRange(DayOfWeek.Monday, new TimeOnly(9, 0, 30), new TimeOnly(17, 0)));
    }

    [Fact]
    public void Touching_ranges_do_not_overlap()
    {
        var morning = new WorkingHoursRange(DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(12, 0));

        morning.Overlaps(new WorkingHoursRange(DayOfWeek.Monday, new TimeOnly(12, 0), new TimeOnly(13, 0))).ShouldBeFalse();
        morning.Overlaps(new WorkingHoursRange(DayOfWeek.Monday, new TimeOnly(11, 59), new TimeOnly(13, 0))).ShouldBeTrue();
        morning.Overlaps(new WorkingHoursRange(DayOfWeek.Tuesday, new TimeOnly(9, 0), new TimeOnly(12, 0))).ShouldBeFalse();
    }
}
