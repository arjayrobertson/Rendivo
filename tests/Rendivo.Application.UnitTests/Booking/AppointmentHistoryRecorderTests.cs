using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Booking;
using Rendivo.Domain.Booking;

namespace Rendivo.Application.UnitTests.Booking;

public class AppointmentHistoryRecorderTests
{
    [Fact]
    [Trait("Rule", "HIS-001")]
    public void The_history_records_every_kind_of_appointment_change()
    {
        var changes = typeof(AppointmentEvent).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.IsAssignableTo(typeof(AppointmentEvent)))
            .ToList();

        changes.ShouldNotBeEmpty();
        foreach (var change in changes)
        {
            typeof(AppointmentHistoryRecorder).IsAssignableTo(typeof(IDomainEventHandler<>).MakeGenericType(change))
                .ShouldBeTrue($"The history doesn't record {change.Name}.");
        }
    }
}
