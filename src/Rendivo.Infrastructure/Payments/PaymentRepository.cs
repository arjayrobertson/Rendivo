using Microsoft.EntityFrameworkCore;
using Rendivo.Application.Payments;
using Rendivo.Domain.Payments;
using Rendivo.Infrastructure.Database;

namespace Rendivo.Infrastructure.Payments;

internal sealed class PaymentRepository(RendivoDbContext db) : IPaymentRepository
{
    public Task<Payment?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.Payments.FirstOrDefaultAsync(payment => payment.Id == id, cancellationToken);

    public Task<Payment?> GetForAppointmentAsync(Guid appointmentId, CancellationToken cancellationToken) =>
        db.Payments.FirstOrDefaultAsync(payment => payment.AppointmentId == appointmentId, cancellationToken);

    public void Add(Payment payment) => db.Payments.Add(payment);
}
