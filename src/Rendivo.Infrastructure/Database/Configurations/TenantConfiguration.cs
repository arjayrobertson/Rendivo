using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Rendivo.Domain.Tenants;

namespace Rendivo.Infrastructure.Database.Configurations;

internal sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    // Durations are stored as whole minutes: SQL Server's time type can't hold more than 24 hours.
    private static readonly ValueConverter<TimeSpan, int> WholeMinutes = new(
        duration => (int)duration.TotalMinutes,
        minutes => TimeSpan.FromMinutes(minutes));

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
            policy.Property(p => p.LeadTime).HasConversion(WholeMinutes).HasColumnName("LeadTimeMinutes");
            policy.Property(p => p.BookingWindow).HasConversion(WholeMinutes).HasColumnName("BookingWindowMinutes");
            policy.Property(p => p.CancellationDeadline).HasConversion(WholeMinutes).HasColumnName("CancellationDeadlineMinutes");
            policy.Property(p => p.MaxGuestBookingsPerDay).HasColumnName("MaxGuestBookingsPerDay");
        });
    }
}
