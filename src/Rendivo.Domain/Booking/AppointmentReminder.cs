using Rendivo.Domain.Common;

namespace Rendivo.Domain.Booking;

/// <summary>
/// A reminder sent for an appointment starting at <see cref="StartUtc"/> (NTF-002). There's at most one per
/// appointment and start, so a reminder is sent once even when its event arrives twice; a moved appointment gets a new one.
/// </summary>
public sealed class AppointmentReminder : Entity, ITenantOwned
{
    /// <summary>How long before an appointment starts its reminder is sent (§ 9).</summary>
    public static readonly TimeSpan LeadTime = TimeSpan.FromHours(24);

    private AppointmentReminder(Guid id, Guid tenantId, Guid appointmentId, DateTime startUtc, DateTime sentAtUtc)
        : base(id)
    {
        TenantId = tenantId;
        AppointmentId = appointmentId;
        StartUtc = startUtc;
        SentAtUtc = sentAtUtc;
    }

    // For EF Core.
    private AppointmentReminder()
    {
    }

    public Guid TenantId { get; private set; }

    public Guid AppointmentId { get; private set; }

    public DateTime StartUtc { get; private set; }

    public DateTime SentAtUtc { get; private set; }

    public static AppointmentReminder For(Appointment appointment, DateTime nowUtc) =>
        new(NewId(), appointment.TenantId, appointment.Id, appointment.StartUtc, nowUtc);
}
