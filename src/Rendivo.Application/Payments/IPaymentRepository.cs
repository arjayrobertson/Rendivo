using Rendivo.Domain.Payments;

namespace Rendivo.Application.Payments;

public interface IPaymentRepository
{
    Task<Payment?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The deposit of an appointment, if it took one.</summary>
    Task<Payment?> GetForAppointmentAsync(Guid appointmentId, CancellationToken cancellationToken);

    void Add(Payment payment);
}
