using Rendivo.Domain.Staff;

namespace Rendivo.Domain.UnitTests.Staff;

public class ScheduleExceptionTests
{
    private static readonly DateTime Now = new(2026, 10, 7, 1, 0, 0, DateTimeKind.Utc);

    [Fact]
    [Trait("Rule", "SCH-004")]
    public void Time_off_may_span_several_days()
    {
        var timeOff = ScheduleException.Create(Guid.NewGuid(), Guid.NewGuid(), Now.AddDays(10), Now.AddDays(17), "  Vacation ", Now);

        timeOff.StartUtc.ShouldBe(Now.AddDays(10));
        timeOff.EndUtc.ShouldBe(Now.AddDays(17));
        timeOff.Reason.ShouldBe("Vacation");
    }

    [Fact]
    public void Time_off_must_end_after_it_starts()
    {
        Should.Throw<ArgumentException>(() => ScheduleException.Create(Guid.NewGuid(), Guid.NewGuid(), Now, Now, null, Now));
        Should.Throw<ArgumentException>(() => ScheduleException.Create(Guid.NewGuid(), Guid.NewGuid(), Now, Now.AddHours(-1), null, Now));
    }

    [Fact]
    [Trait("Rule", "TIME-001")]
    public void Time_off_is_given_in_UTC()
    {
        var local = DateTime.SpecifyKind(Now, DateTimeKind.Local);

        Should.Throw<ArgumentException>(() => ScheduleException.Create(Guid.NewGuid(), Guid.NewGuid(), local, local.AddHours(1), null, Now));
    }

    [Fact]
    public void A_blank_reason_is_no_reason()
    {
        ScheduleException.Create(Guid.NewGuid(), Guid.NewGuid(), Now, Now.AddHours(1), "   ", Now).Reason.ShouldBeNull();
    }
}

public class StaffInvitationTests
{
    private static readonly DateTime Now = new(2026, 10, 7, 1, 0, 0, DateTimeKind.Utc);

    [Fact]
    [Trait("Rule", "AUTH-011")]
    public void An_invitation_expires_after_seven_days()
    {
        var invitation = StaffInvitation.Create(Guid.NewGuid(), Guid.NewGuid(), "HASH", Now);

        invitation.ExpiresAtUtc.ShouldBe(Now.AddDays(7));
        invitation.CanBeAcceptedAt(Now.AddDays(7).AddTicks(-1)).ShouldBeTrue();
        invitation.CanBeAcceptedAt(Now.AddDays(7)).ShouldBeFalse();
    }

    [Fact]
    [Trait("Rule", "AUTH-011")]
    public void An_invitation_is_accepted_once()
    {
        var invitation = StaffInvitation.Create(Guid.NewGuid(), Guid.NewGuid(), "HASH", Now);

        invitation.Accept(Now.AddHours(1));

        invitation.AcceptedAtUtc.ShouldBe(Now.AddHours(1));
        invitation.CanBeAcceptedAt(Now.AddHours(2)).ShouldBeFalse();
        Should.Throw<InvalidOperationException>(() => invitation.Accept(Now.AddHours(2)));
    }
}
