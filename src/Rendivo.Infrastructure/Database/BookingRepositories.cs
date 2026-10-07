using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Booking;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Customers;
using Rendivo.Domain.Users;

namespace Rendivo.Infrastructure.Database;

internal sealed class CustomerRepository(RendivoDbContext db) : ICustomerRepository
{
    public Task<Customer?> GetByEmailAsync(EmailAddress email, CancellationToken cancellationToken) =>
        db.Customers.SingleOrDefaultAsync(customer => customer.Email == email, cancellationToken);

    public async Task<IReadOnlyList<Customer>> ListByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0 ? [] : await db.Customers.Where(customer => ids.Contains(customer.Id)).ToListAsync(cancellationToken);

    public void Add(Customer customer) => db.Customers.Add(customer);
}

internal sealed class AppointmentRepository(RendivoDbContext db) : IAppointmentRepository
{
    public Task<Appointment?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.Appointments.SingleOrDefaultAsync(appointment => appointment.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Appointment>> ListAsync(
        DateTime fromUtc,
        DateTime toUtc,
        Guid? staffMemberId,
        CancellationToken cancellationToken) =>
        await db.Appointments
            .Where(appointment => appointment.StartUtc < toUtc && appointment.EndUtc > fromUtc
                && (staffMemberId == null || appointment.StaffMemberId == staffMemberId))
            .OrderBy(appointment => appointment.StartUtc)
            .ThenBy(appointment => appointment.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Appointment>> ListActiveOverlappingAsync(
        Guid staffMemberId,
        DateTime fromUtc,
        DateTime toUtc,
        DateTime nowUtc,
        CancellationToken cancellationToken) =>
        await Active(nowUtc)
            .Where(appointment => appointment.StaffMemberId == staffMemberId
                && appointment.StartUtc < toUtc
                && appointment.BlockedUntilUtc > fromUtc)
            .ToListAsync(cancellationToken);

    public Task<bool> AnyActiveUpcomingAsync(Guid? staffMemberId, Guid? serviceId, DateTime nowUtc, CancellationToken cancellationToken) =>
        Active(nowUtc).AnyAsync(
            appointment => appointment.StartUtc > nowUtc
                && (staffMemberId == null || appointment.StaffMemberId == staffMemberId)
                && (serviceId == null || appointment.ServiceId == serviceId),
            cancellationToken);

    public void Add(Appointment appointment) => db.Appointments.Add(appointment);

    public void ExpectVersion(Appointment appointment, byte[] rowVersion) =>
        db.Entry(appointment).Property(entry => entry.RowVersion).OriginalValue = rowVersion;

    // Confirmed, or pending and not expired: only these block time (BKG-002, GST-009).
    private IQueryable<Appointment> Active(DateTime nowUtc) =>
        db.Appointments.Where(appointment => appointment.Status == AppointmentStatus.Confirmed
            || (appointment.Status == AppointmentStatus.Pending && appointment.PendingExpiresAtUtc > nowUtc));
}

/// <summary>
/// SQL Server application locks (<c>sp_getapplock</c>) owned by the current transaction, so they're released when it
/// commits or rolls back (decision #8).
/// </summary>
internal sealed class SqlServerScheduleLock(RendivoDbContext db) : IScheduleLock
{
    private const int LockTimeoutMilliseconds = 15_000;

    public async Task LockStaffDaysAsync(IEnumerable<StaffDay> days, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Schedule locks are held by a transaction; start one first.");
        }

        foreach (var day in days.Distinct().Order())
        {
            var resource = $"rendivo:staff-day:{day.TenantId:N}:{day.StaffMemberId:N}:{day.Date:yyyyMMdd}";
            var result = new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
            await db.Database.ExecuteSqlRawAsync(
                "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = @timeout",
                [result, new SqlParameter("@resource", resource), new SqlParameter("@timeout", LockTimeoutMilliseconds)],
                cancellationToken);

            // 0 and 1 mean granted; negative values mean timed out, cancelled, or a deadlock victim.
            if ((int)result.Value < 0)
            {
                throw new ConcurrencyConflictException(
                    $"Couldn't lock {resource} (sp_getapplock returned {result.Value}).", new TimeoutException());
            }
        }
    }
}
