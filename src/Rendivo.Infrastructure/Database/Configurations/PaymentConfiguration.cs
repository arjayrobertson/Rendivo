using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Payments;

namespace Rendivo.Infrastructure.Database.Configurations;

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("Payments");
        builder.HasKey(payment => payment.Id);
        builder.Property(payment => payment.Id).ValueGeneratedNever();

        // One deposit per booking, of the same business (#40).
        builder.HasOne<Appointment>().WithMany()
            .HasForeignKey(payment => new { payment.TenantId, payment.AppointmentId })
            .HasPrincipalKey(appointment => new { appointment.TenantId, appointment.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(payment => new { payment.TenantId, payment.AppointmentId }).IsUnique();

        builder.Property(payment => payment.Amount).HasPrecision(10, 2);
        builder.Property(payment => payment.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(payment => payment.Provider).HasMaxLength(Payment.ProviderMaxLength);
        builder.Property(payment => payment.ProviderReference).HasMaxLength(Payment.ProviderReferenceMaxLength).IsUnicode(false);
        builder.Property(payment => payment.CheckoutUrl).HasMaxLength(Payment.CheckoutUrlMaxLength);
        builder.Property(payment => payment.RowVersion).IsRowVersion();
    }
}
