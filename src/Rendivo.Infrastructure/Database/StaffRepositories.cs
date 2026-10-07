using Microsoft.EntityFrameworkCore;
using Rendivo.Application.Catalog;
using Rendivo.Application.Staff;
using Rendivo.Domain.Catalog;
using Rendivo.Domain.Staff;

namespace Rendivo.Infrastructure.Database;

// Every query here is limited to the current tenant by the tenant query filter (TEN-003).

internal sealed class ServiceRepository(RendivoDbContext db) : IServiceRepository
{
    public Task<Service?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.Services.SingleOrDefaultAsync(service => service.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Service>> ListAsync(bool includeInactive, CancellationToken cancellationToken) =>
        await db.Services
            .Where(service => includeInactive || service.IsActive)
            .OrderBy(service => service.Name)
            .ThenBy(service => service.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlySet<Guid>> FindExistingIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var existing = await db.Services
            .Where(service => ids.Contains(service.Id))
            .Select(service => service.Id)
            .ToListAsync(cancellationToken);

        return existing.ToHashSet();
    }

    public void Add(Service service) => db.Services.Add(service);
}

internal sealed class StaffMemberRepository(RendivoDbContext db) : IStaffMemberRepository
{
    public Task<StaffMember?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        WithSchedule().SingleOrDefaultAsync(staffMember => staffMember.Id == id, cancellationToken);

    public Task<StaffMember?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken) =>
        WithSchedule().SingleOrDefaultAsync(staffMember => staffMember.UserId == userId, cancellationToken);

    public async Task<IReadOnlyList<StaffMember>> ListAsync(CancellationToken cancellationToken) =>
        await db.StaffMembers
            .Include(staffMember => staffMember.Services)
            .OrderBy(staffMember => staffMember.DisplayName)
            .ThenBy(staffMember => staffMember.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StaffMember>> ListActiveAsync(Guid? serviceId, CancellationToken cancellationToken) =>
        await db.StaffMembers
            .Include(staffMember => staffMember.Services)
            .Where(staffMember => staffMember.IsActive
                && (serviceId == null || staffMember.Services.Any(assignment => assignment.ServiceId == serviceId)))
            .OrderBy(staffMember => staffMember.DisplayName)
            .ThenBy(staffMember => staffMember.Id)
            .ToListAsync(cancellationToken);

    public void Add(StaffMember staffMember) => db.StaffMembers.Add(staffMember);

    private IQueryable<StaffMember> WithSchedule() =>
        db.StaffMembers
            .Include(staffMember => staffMember.Services)
            .Include(staffMember => staffMember.WorkingHours)
            .AsSplitQuery();
}

internal sealed class ScheduleExceptionRepository(RendivoDbContext db) : IScheduleExceptionRepository
{
    public Task<ScheduleException?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.ScheduleExceptions.SingleOrDefaultAsync(exception => exception.Id == id, cancellationToken);

    public async Task<IReadOnlyList<ScheduleException>> ListForStaffMemberAsync(
        Guid staffMemberId,
        DateTime fromUtc,
        CancellationToken cancellationToken) =>
        await db.ScheduleExceptions
            .Where(exception => exception.StaffMemberId == staffMemberId && exception.EndUtc > fromUtc)
            .OrderBy(exception => exception.StartUtc)
            .ThenBy(exception => exception.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ScheduleException>> ListOverlappingAsync(
        Guid staffMemberId,
        DateTime fromUtc,
        DateTime toUtc,
        CancellationToken cancellationToken) =>
        await db.ScheduleExceptions
            .Where(exception => exception.StaffMemberId == staffMemberId && exception.StartUtc < toUtc && exception.EndUtc > fromUtc)
            .ToListAsync(cancellationToken);

    public void Add(ScheduleException scheduleException) => db.ScheduleExceptions.Add(scheduleException);

    public void Remove(ScheduleException scheduleException) => db.ScheduleExceptions.Remove(scheduleException);
}

internal sealed class StaffInvitationRepository(RendivoDbContext db) : IStaffInvitationRepository
{
    public Task<StaffInvitation?> GetByCodeHashAsync(string codeHash, CancellationToken cancellationToken) =>
        db.StaffInvitations.SingleOrDefaultAsync(invitation => invitation.CodeHash == codeHash, cancellationToken);

    public async Task RemoveUnusedAsync(Guid staffMemberId, CancellationToken cancellationToken)
    {
        var unused = await db.StaffInvitations
            .Where(invitation => invitation.StaffMemberId == staffMemberId && invitation.AcceptedAtUtc == null)
            .ToListAsync(cancellationToken);

        db.StaffInvitations.RemoveRange(unused);
    }

    public void Add(StaffInvitation invitation) => db.StaffInvitations.Add(invitation);
}
