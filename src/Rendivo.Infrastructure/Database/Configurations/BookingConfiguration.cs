using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Catalog;
using Rendivo.Domain.Customers;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;
using Rendivo.Domain.Users;
using Rendivo.Domain.Verification;

namespace Rendivo.Infrastructure.Database.Configurations;

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("Customers");
        builder.HasKey(customer => customer.Id);
        builder.Property(customer => customer.Id).ValueGeneratedNever();
        builder.HasAlternateKey(customer => new { customer.TenantId, customer.Id });

        builder.HasOne<Tenant>().WithMany().HasForeignKey(customer => customer.TenantId).OnDelete(DeleteBehavior.Restrict);

        // A registered customer's account must be a member of the same tenant (from 1E).
        builder.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(customer => new { customer.TenantId, customer.UserId })
            .HasPrincipalKey(membership => new { membership.TenantId, membership.UserId })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(customer => new { customer.TenantId, customer.UserId }).IsUnique().HasFilter("[UserId] IS NOT NULL");

        builder.Property(customer => customer.Name).HasMaxLength(Customer.NameMaxLength);
        builder.Property(customer => customer.Email)
            .HasConversion(email => email.Value, value => EmailAddress.Create(value))
            .HasMaxLength(EmailAddress.MaxLength);
        builder.HasIndex(customer => new { customer.TenantId, customer.Email }).IsUnique();

        // Across businesses: linking an account to every business's customer with its email (GST-011).
        builder.HasIndex(customer => customer.Email).HasFilter("[UserId] IS NULL");
        builder.Property(customer => customer.Phone).HasMaxLength(Customer.PhoneMaxLength);
    }
}

internal sealed class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> builder)
    {
        builder.ToTable("Appointments");

        // Rows are stored in the order overlap checks read them: one staff member's appointments by start (#31).
        builder.HasKey(appointment => appointment.Id).IsClustered(false);
        builder.Property(appointment => appointment.Id).ValueGeneratedNever();
        builder.HasIndex(appointment => new { appointment.TenantId, appointment.StaffMemberId, appointment.StartUtc }).IsClustered();
        builder.HasAlternateKey(appointment => new { appointment.TenantId, appointment.Id });

        builder.HasOne<StaffMember>().WithMany()
            .HasForeignKey(appointment => new { appointment.TenantId, appointment.StaffMemberId })
            .HasPrincipalKey(staffMember => new { staffMember.TenantId, staffMember.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Service>().WithMany()
            .HasForeignKey(appointment => new { appointment.TenantId, appointment.ServiceId })
            .HasPrincipalKey(service => new { service.TenantId, service.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany()
            .HasForeignKey(appointment => new { appointment.TenantId, appointment.CustomerId })
            .HasPrincipalKey(customer => new { customer.TenantId, customer.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(appointment => new { appointment.TenantId, appointment.CustomerId, appointment.StartUtc });

        builder.Property(appointment => appointment.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(appointment => appointment.PriceAtBooking).HasPrecision(10, 2);
        builder.Property(appointment => appointment.DepositAmount).HasPrecision(10, 2);
        builder.Property(appointment => appointment.RowVersion).IsRowVersion();
        builder.Property(appointment => appointment.ManageTokenHash).HasMaxLength(64).IsUnicode(false).IsFixedLength();
        builder.Ignore(appointment => appointment.Duration);
        builder.Ignore(appointment => appointment.Buffer);
    }
}

internal sealed class AppointmentHistoryEntryConfiguration : IEntityTypeConfiguration<AppointmentHistoryEntry>
{
    public void Configure(EntityTypeBuilder<AppointmentHistoryEntry> builder)
    {
        builder.ToTable("AppointmentHistory");

        // Rows are stored in the order they're read: one appointment's changes by time (#31). The key is the event's ID,
        // so an event recorded twice is refused (HIS-002).
        builder.HasKey(entry => entry.Id).IsClustered(false);
        builder.Property(entry => entry.Id).ValueGeneratedNever();
        builder.HasIndex(entry => new { entry.TenantId, entry.AppointmentId, entry.OccurredAtUtc }).IsClustered();

        builder.HasOne<Appointment>().WithMany()
            .HasForeignKey(entry => new { entry.TenantId, entry.AppointmentId })
            .HasPrincipalKey(appointment => new { appointment.TenantId, appointment.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(entry => entry.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(entry => entry.Status).HasConversion<string>().HasMaxLength(20);
    }
}

internal sealed class AppointmentReminderConfiguration : IEntityTypeConfiguration<AppointmentReminder>
{
    public void Configure(EntityTypeBuilder<AppointmentReminder> builder)
    {
        builder.ToTable("AppointmentReminders");
        builder.HasKey(reminder => reminder.Id);
        builder.Property(reminder => reminder.Id).ValueGeneratedNever();

        builder.HasOne<Appointment>().WithMany()
            .HasForeignKey(reminder => new { reminder.TenantId, reminder.AppointmentId })
            .HasPrincipalKey(appointment => new { appointment.TenantId, appointment.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // One reminder per appointment and start, even when its event arrives twice (NTF-002).
        builder.HasIndex(reminder => new { reminder.TenantId, reminder.AppointmentId, reminder.StartUtc }).IsUnique();
    }
}

internal sealed class VerificationCodeConfiguration : IEntityTypeConfiguration<VerificationCode>
{
    public void Configure(EntityTypeBuilder<VerificationCode> builder)
    {
        builder.ToTable("VerificationCodes");
        builder.HasKey(code => code.Id);
        builder.Property(code => code.Id).ValueGeneratedNever();

        builder.HasOne<Tenant>().WithMany().HasForeignKey(code => code.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Appointment>().WithMany()
            .HasForeignKey(code => new { code.TenantId, code.AppointmentId })
            .HasPrincipalKey(appointment => new { appointment.TenantId, appointment.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(code => code.UserId).IsRequired(false).OnDelete(DeleteBehavior.Restrict);

        builder.Property(code => code.Email)
            .HasConversion(email => email.Value, value => EmailAddress.Create(value))
            .HasMaxLength(EmailAddress.MaxLength);
        builder.Property(code => code.CodeHash).HasMaxLength(64).IsUnicode(false).IsFixedLength();
        builder.Property(code => code.RequestedFromIp).HasMaxLength(VerificationCode.IpAddressMaxLength).IsUnicode(false);
        builder.Property(code => code.RowVersion).IsRowVersion();

        // Each code is for a booking or an account, never both.
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_VerificationCodes_Subject",
            "([AppointmentId] IS NOT NULL AND [UserId] IS NULL) OR ([AppointmentId] IS NULL AND [UserId] IS NOT NULL)"));

        builder.HasIndex(code => new { code.TenantId, code.AppointmentId, code.CreatedAtUtc });

        // Across businesses: account codes are found by account, which isn't tenant-owned, and the send limits count
        // codes from every business (GST-010).
        builder.HasIndex(code => new { code.UserId, code.CreatedAtUtc }).HasFilter("[UserId] IS NOT NULL");
        builder.HasIndex(code => new { code.Email, code.CreatedAtUtc });
        builder.HasIndex(code => new { code.RequestedFromIp, code.CreatedAtUtc }).HasFilter("[RequestedFromIp] IS NOT NULL");
    }
}
