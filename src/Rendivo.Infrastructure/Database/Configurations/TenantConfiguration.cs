using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rendivo.Domain.Tenants;

namespace Rendivo.Infrastructure.Database.Configurations;

internal sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> builder)
    {
        builder.ToTable("Tenants");
        builder.HasKey(tenant => tenant.Id);
        builder.Property(tenant => tenant.Id).ValueGeneratedNever();

        builder.Property(tenant => tenant.Name).HasMaxLength(Tenant.NameMaxLength);

        builder.Property(tenant => tenant.Slug)
            .HasConversion(slug => slug.Value, value => Slug.Create(value))
            .HasMaxLength(Slug.MaxLength)
            .IsUnicode(false);
        builder.HasIndex(tenant => tenant.Slug).IsUnique();

        builder.Property(tenant => tenant.TimeZoneId).HasMaxLength(TimeZones.MaxIdLength).IsUnicode(false);

        builder.ComplexProperty(tenant => tenant.BookingPolicy, policy =>
        {
            policy.Property(p => p.LeadTime).HasConversion(Converters.WholeMinutes).HasColumnName("LeadTimeMinutes");
            policy.Property(p => p.BookingWindow).HasConversion(Converters.WholeMinutes).HasColumnName("BookingWindowMinutes");
            policy.Property(p => p.CancellationDeadline).HasConversion(Converters.WholeMinutes).HasColumnName("CancellationDeadlineMinutes");
            policy.Property(p => p.MaxGuestBookingsPerDay).HasColumnName("MaxGuestBookingsPerDay");
            policy.Property(p => p.SlotInterval).HasConversion(Converters.WholeMinutes).HasColumnName("SlotIntervalMinutes");
        });
    }
}
