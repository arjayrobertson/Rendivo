using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rendivo.Domain.Catalog;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;

namespace Rendivo.Infrastructure.Database.Configurations;

// Every reference between tenant-owned tables includes TenantId, matched against the parent's (TenantId, Id),
// so the database itself refuses a reference to another tenant's record (TEN-005).

internal sealed class StaffMemberConfiguration : IEntityTypeConfiguration<StaffMember>
{
    public void Configure(EntityTypeBuilder<StaffMember> builder)
    {
        builder.ToTable("StaffMembers");
        builder.HasKey(staffMember => staffMember.Id);
        builder.Property(staffMember => staffMember.Id).ValueGeneratedNever();
        builder.HasAlternateKey(staffMember => new { staffMember.TenantId, staffMember.Id });

        builder.HasOne<Tenant>().WithMany().HasForeignKey(staffMember => staffMember.TenantId).OnDelete(DeleteBehavior.Restrict);

        // The linked account must be a member of the same tenant (AUTH-011), and can be one staff member only.
        builder.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(staffMember => new { staffMember.TenantId, staffMember.UserId })
            .HasPrincipalKey(membership => new { membership.TenantId, membership.UserId })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(staffMember => new { staffMember.TenantId, staffMember.UserId })
            .IsUnique()
            .HasFilter("[UserId] IS NOT NULL");

        builder.Property(staffMember => staffMember.DisplayName).HasMaxLength(StaffMember.DisplayNameMaxLength);
        builder.HasIndex(staffMember => new { staffMember.TenantId, staffMember.DisplayName });

        builder.HasMany(staffMember => staffMember.Services).WithOne()
            .HasForeignKey(assignment => new { assignment.TenantId, assignment.StaffMemberId })
            .HasPrincipalKey(staffMember => new { staffMember.TenantId, staffMember.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(staffMember => staffMember.Services).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(staffMember => staffMember.WorkingHours).WithOne()
            .HasForeignKey(hours => new { hours.TenantId, hours.StaffMemberId })
            .HasPrincipalKey(staffMember => new { staffMember.TenantId, staffMember.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(staffMember => staffMember.WorkingHours).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class StaffServiceConfiguration : IEntityTypeConfiguration<StaffService>
{
    public void Configure(EntityTypeBuilder<StaffService> builder)
    {
        builder.ToTable("StaffServices");
        builder.HasKey(assignment => new { assignment.TenantId, assignment.StaffMemberId, assignment.ServiceId });

        builder.HasOne<Service>().WithMany()
            .HasForeignKey(assignment => new { assignment.TenantId, assignment.ServiceId })
            .HasPrincipalKey(service => new { service.TenantId, service.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class WorkingHoursConfiguration : IEntityTypeConfiguration<WorkingHours>
{
    public void Configure(EntityTypeBuilder<WorkingHours> builder)
    {
        builder.ToTable("WorkingHours");
        builder.HasKey(hours => hours.Id);
        builder.Property(hours => hours.Id).ValueGeneratedNever();

        builder.Property(hours => hours.StartLocal).HasPrecision(0);
        builder.Property(hours => hours.EndLocal).HasPrecision(0);

        builder.HasIndex(hours => new { hours.TenantId, hours.StaffMemberId, hours.DayOfWeek });
    }
}

internal sealed class ScheduleExceptionConfiguration : IEntityTypeConfiguration<ScheduleException>
{
    public void Configure(EntityTypeBuilder<ScheduleException> builder)
    {
        builder.ToTable("ScheduleExceptions");
        builder.HasKey(exception => exception.Id);
        builder.Property(exception => exception.Id).ValueGeneratedNever();

        builder.HasOne<StaffMember>().WithMany()
            .HasForeignKey(exception => new { exception.TenantId, exception.StaffMemberId })
            .HasPrincipalKey(staffMember => new { staffMember.TenantId, staffMember.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(exception => exception.Reason).HasMaxLength(ScheduleException.ReasonMaxLength);

        // Availability and booking look for exceptions of one staff member around a time (1C, 1D).
        builder.HasIndex(exception => new { exception.TenantId, exception.StaffMemberId, exception.StartUtc });
    }
}

internal sealed class StaffInvitationConfiguration : IEntityTypeConfiguration<StaffInvitation>
{
    public void Configure(EntityTypeBuilder<StaffInvitation> builder)
    {
        builder.ToTable("StaffInvitations");
        builder.HasKey(invitation => invitation.Id);
        builder.Property(invitation => invitation.Id).ValueGeneratedNever();

        builder.HasOne<StaffMember>().WithMany()
            .HasForeignKey(invitation => new { invitation.TenantId, invitation.StaffMemberId })
            .HasPrincipalKey(staffMember => new { staffMember.TenantId, staffMember.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(invitation => invitation.CodeHash).HasMaxLength(64).IsUnicode(false).IsFixedLength();
        builder.HasIndex(invitation => new { invitation.TenantId, invitation.CodeHash }).IsUnique();

        // Saving an acceptance checks the invitation is still unused, so a code works once even under races.
        builder.Property(invitation => invitation.AcceptedAtUtc).IsConcurrencyToken();
    }
}
