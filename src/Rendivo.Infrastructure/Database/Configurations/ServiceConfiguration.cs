using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rendivo.Domain.Catalog;
using Rendivo.Domain.Tenants;

namespace Rendivo.Infrastructure.Database.Configurations;

internal sealed class ServiceConfiguration : IEntityTypeConfiguration<Service>
{
    public void Configure(EntityTypeBuilder<Service> builder)
    {
        builder.ToTable("Services");
        builder.HasKey(service => service.Id);
        builder.Property(service => service.Id).ValueGeneratedNever();

        // Rows of other tables point at a service together with its tenant, so they can't cross tenants.
        builder.HasAlternateKey(service => new { service.TenantId, service.Id });
        builder.HasOne<Tenant>().WithMany().HasForeignKey(service => service.TenantId).OnDelete(DeleteBehavior.Restrict);

        builder.Property(service => service.Name).HasMaxLength(Service.NameMaxLength);
        builder.Property(service => service.Duration).HasConversion(Converters.WholeMinutes).HasColumnName("DurationMinutes");
        builder.Property(service => service.Buffer).HasConversion(Converters.WholeMinutes).HasColumnName("BufferMinutes");
        builder.Property(service => service.Price).HasPrecision(10, 2);
        builder.Property(service => service.Deposit).HasPrecision(10, 2);

        builder.HasIndex(service => new { service.TenantId, service.Name });
    }
}
