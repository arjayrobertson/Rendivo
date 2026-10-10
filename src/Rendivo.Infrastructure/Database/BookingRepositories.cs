using System.Data;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Telemetry;
using Rendivo.Application.Booking;
using Rendivo.Application.Customers;
using Rendivo.Application.Verification;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Customers;
using Rendivo.Domain.Users;
using Rendivo.Domain.Verification;

namespace Rendivo.Infrastructure.Database;

internal sealed class CustomerRepository(RendivoDbContext db) : ICustomerRepository
{
    public Task<Customer?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.Customers.SingleOrDefaultAsync(customer => customer.Id == id, cancellationToken);

    public Task<Customer?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Customers.SingleOrDefaultAsync(customer => customer.UserId == userId, cancellationToken);

    public Task<Customer?> GetByEmailAsync(EmailAddress email, CancellationToken cancellationToken) =>
        db.Customers.SingleOrDefaultAsync(customer => customer.Email == email, cancellationToken);

    public async Task<IReadOnlyList<Customer>> ListByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0 ? [] : await db.Customers.Where(customer => ids.Contains(customer.Id)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Customer>> SearchByNameAsync(string? search, int limit, CancellationToken cancellationToken) =>
        await db.Customers
            .Where(customer => string.IsNullOrEmpty(search) || customer.Name.Contains(search))
            .OrderBy(customer => customer.Name)
            .ThenBy(customer => customer.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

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

    public async Task<IReadOnlyDictionary<Guid, CustomerOutcomes>> CountOutcomesAsync(
        IReadOnlyCollection<Guid> customerIds,
        CancellationToken cancellationToken)
    {
        if (customerIds.Count == 0)
        {
            return new Dictionary<Guid, CustomerOutcomes>();
        }

        // Counted from the appointments, so the counts are always current (decision #85).
        var counts = await db.Appointments
            .Where(appointment => customerIds.Contains(appointment.CustomerId)
                && (appointment.Status == AppointmentStatus.Completed || appointment.Status == AppointmentStatus.NoShow))
            .GroupBy(appointment => appointment.CustomerId)
            .Select(group => new
            {
                CustomerId = group.Key,
                Completed = group.Count(appointment => appointment.Status == AppointmentStatus.Completed),
                NoShows = group.Count(appointment => appointment.Status == AppointmentStatus.NoShow),
            })
            .ToListAsync(cancellationToken);

        return counts.ToDictionary(count => count.CustomerId, count => new CustomerOutcomes(count.Completed, count.NoShows));
    }

    public async Task<IReadOnlyList<Appointment>> ListForCustomerAsync(Guid customerId, CancellationToken cancellationToken) =>
        await db.Appointments
            .Where(appointment => appointment.CustomerId == customerId)
            .OrderBy(appointment => appointment.StartUtc)
            .ThenBy(appointment => appointment.Id)
            .ToListAsync(cancellationToken);

    public Task<int> CountActiveForCustomerAsync(
        Guid customerId,
        DateTime fromUtc,
        DateTime toUtc,
        DateTime nowUtc,
        Guid? ignoreAppointmentId,
        CancellationToken cancellationToken) =>
        Active(nowUtc).CountAsync(
            appointment => appointment.CustomerId == customerId
                && appointment.StartUtc >= fromUtc
                && appointment.StartUtc < toUtc
                && appointment.Id != ignoreAppointmentId,
            cancellationToken);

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

internal sealed class CustomerDirectory(RendivoDbContext db) : ICustomerDirectory
{
    public async Task<IReadOnlyList<Guid>> ListTenantsWithUnlinkedCustomerAsync(EmailAddress email, CancellationToken cancellationToken) =>
        // Across tenants on purpose (GST-011): only the businesses' IDs leave this query; each is then linked acting
        // in its own tenant.
        await db.Customers
            .IgnoreQueryFilters([RendivoDbContext.TenantFilter])
            .Where(customer => customer.Email == email && customer.UserId == null)
            .Select(customer => customer.TenantId)
            .Distinct()
            .ToListAsync(cancellationToken);
}

internal sealed class AppointmentHistoryRepository(RendivoDbContext db) : IAppointmentHistoryRepository
{
    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
        db.AppointmentHistory.AnyAsync(entry => entry.Id == id, cancellationToken);

    public async Task<IReadOnlyList<AppointmentHistoryEntry>> ListAsync(Guid appointmentId, CancellationToken cancellationToken) =>
        await db.AppointmentHistory
            .Where(entry => entry.AppointmentId == appointmentId)
            .OrderBy(entry => entry.OccurredAtUtc)
            .ThenBy(entry => entry.Id)
            .ToListAsync(cancellationToken);

    public void Add(AppointmentHistoryEntry entry) => db.AppointmentHistory.Add(entry);
}

internal sealed class AppointmentReminderRepository(RendivoDbContext db) : IAppointmentReminderRepository
{
    public Task<bool> ExistsAsync(Guid appointmentId, DateTime startUtc, CancellationToken cancellationToken) =>
        db.AppointmentReminders.AnyAsync(reminder => reminder.AppointmentId == appointmentId && reminder.StartUtc == startUtc, cancellationToken);

    public void Add(AppointmentReminder reminder) => db.AppointmentReminders.Add(reminder);
}

internal sealed class VerificationCodeRepository(RendivoDbContext db) : IVerificationCodeRepository
{
    public Task<VerificationCode?> GetLatestForAppointmentAsync(Guid appointmentId, CancellationToken cancellationToken) =>
        db.VerificationCodes
            .Where(code => code.AppointmentId == appointmentId)
            .OrderByDescending(code => code.CreatedAtUtc)
            .ThenByDescending(code => code.Id)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<VerificationCode?> GetLatestForAccountAsync(Guid userId, CancellationToken cancellationToken) =>
        db.VerificationCodes
            .Where(code => code.UserId == userId)
            .OrderByDescending(code => code.CreatedAtUtc)
            .ThenByDescending(code => code.Id)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<(int ToEmail, int FromIpAddress)> CountSentSinceAsync(
        EmailAddress email,
        string? ipAddress,
        DateTime sinceUtc,
        CancellationToken cancellationToken)
    {
        // Across businesses on purpose: the limits protect the inbox and the server, not one business (GST-010).
        var everywhere = db.VerificationCodes
            .IgnoreQueryFilters([RendivoDbContext.TenantFilter])
            .Where(code => code.CreatedAtUtc >= sinceUtc);
        var toEmail = await everywhere.CountAsync(code => code.Email == email, cancellationToken);
        var fromIpAddress = ipAddress is null
            ? 0
            : await everywhere.CountAsync(code => code.RequestedFromIp == ipAddress, cancellationToken);

        return (toEmail, fromIpAddress);
    }

    public void Add(VerificationCode code) => db.VerificationCodes.Add(code);
}

/// <summary>
/// SQL Server application locks (<c>sp_getapplock</c>) owned by the current transaction, so they're released when it
/// commits or rolls back (decision #8). How long each takes to get is measured (OBS-003).
/// </summary>
internal sealed class SqlServerBookingLocks(RendivoDbContext db, RendivoMetrics metrics) : IBookingLocks
{
    private const int LockTimeoutMilliseconds = 15_000;

    public Task LockGuestDayAsync(GuestDay day, CancellationToken cancellationToken) =>
        LockAsync("guest-day", $"{day.TenantId:N}:{HashOf(day.Email.Value)}:{day.Date:yyyyMMdd}", cancellationToken);

    public async Task LockStaffDaysAsync(IEnumerable<StaffDay> days, CancellationToken cancellationToken)
    {
        foreach (var day in days.Distinct().Order())
        {
            await LockAsync("staff-day", $"{day.TenantId:N}:{day.StaffMemberId:N}:{day.Date:yyyyMMdd}", cancellationToken);
        }
    }

    public async Task LockCodeSendsAsync(EmailAddress email, string? ipAddress, CancellationToken cancellationToken)
    {
        await LockAsync("code-email", HashOf(email.Value), cancellationToken);
        if (ipAddress is not null)
        {
            await LockAsync("code-ip", HashOf(ipAddress), cancellationToken);
        }
    }

    public Task LockCodeAttemptsAsync(Guid subjectId, CancellationToken cancellationToken) =>
        LockAsync("code-attempts", $"{subjectId:N}", cancellationToken);

    // Lock names are at most 255 characters, and an email address can be 254: lock on a hash of it.
    private static string HashOf(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <param name="kind">Part of the lock's name, and how its wait is measured.</param>
    private async Task LockAsync(string kind, string key, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Booking locks are held by a transaction; start one first.");
        }

        var resource = $"rendivo:{kind}:{key}";
        var result = new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
        var startedAt = Stopwatch.GetTimestamp();
        await db.Database.ExecuteSqlRawAsync(
            "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = @timeout",
            [result, new SqlParameter("@resource", resource), new SqlParameter("@timeout", LockTimeoutMilliseconds)],
            cancellationToken);

        // 0 and 1 mean granted; negative values mean timed out, cancelled, or a deadlock victim.
        var granted = (int)result.Value >= 0;
        metrics.RecordLockWait(kind, granted ? "acquired" : "timed_out", Stopwatch.GetElapsedTime(startedAt));
        if (!granted)
        {
            throw new ConcurrencyConflictException(
                $"Couldn't lock {resource} (sp_getapplock returned {result.Value}).", new TimeoutException());
        }
    }
}
