using Rendivo.Domain.Booking;
using Rendivo.Domain.Customers;
using Rendivo.Domain.Users;

namespace Rendivo.Application.Booking;

/// <summary>The current tenant's customers.</summary>
public interface ICustomerRepository
{
    Task<Customer?> GetByEmailAsync(EmailAddress email, CancellationToken cancellationToken);

    Task<IReadOnlyList<Customer>> ListByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    void Add(Customer customer);
}

/// <summary>The current tenant's appointments.</summary>
public interface IAppointmentRepository
{
    Task<Appointment?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Appointments in any status that overlap <c>[fromUtc, toUtc)</c>, earliest first; one staff member's when given.</summary>
    Task<IReadOnlyList<Appointment>> ListAsync(DateTime fromUtc, DateTime toUtc, Guid? staffMemberId, CancellationToken cancellationToken);

    /// <summary>A staff member's appointments active at <paramref name="nowUtc"/> whose <c>[StartUtc, BlockedUntilUtc)</c> overlaps <c>[fromUtc, toUtc)</c>.</summary>
    Task<IReadOnlyList<Appointment>> ListActiveOverlappingAsync(
        Guid staffMemberId,
        DateTime fromUtc,
        DateTime toUtc,
        DateTime nowUtc,
        CancellationToken cancellationToken);

    /// <summary>Whether a staff member or service has an active appointment starting after <paramref name="nowUtc"/> (SVC-008).</summary>
    Task<bool> AnyActiveUpcomingAsync(Guid? staffMemberId, Guid? serviceId, DateTime nowUtc, CancellationToken cancellationToken);

    void Add(Appointment appointment);

    /// <summary>Saving the appointment will fail unless it's still at <paramref name="rowVersion"/> (STS-004).</summary>
    void ExpectVersion(Appointment appointment, byte[] rowVersion);
}
