using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rendivo.Domain.Tenants;
using Rendivo.Domain.Users;

namespace Rendivo.Infrastructure.Database.Configurations;

internal sealed class TenantMembershipConfiguration : IEntityTypeConfiguration<TenantMembership>
{
    public void Configure(EntityTypeBuilder<TenantMembership> builder)
    {
        builder.ToTable("TenantMemberships");
        builder.HasKey(membership => membership.Id);
        builder.Property(membership => membership.Id).ValueGeneratedNever();

        builder.HasOne<Tenant>().WithMany().HasForeignKey(membership => membership.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(membership => membership.UserId).OnDelete(DeleteBehavior.Restrict);

        // One membership per user per tenant (AUTH-001). A key, so a staff member's account link can point at it.
        builder.HasAlternateKey(membership => new { membership.TenantId, membership.UserId });

        // The one index that doesn't start with TenantId: sign-in finds a user's memberships across tenants.
        builder.HasIndex(membership => membership.UserId);
    }
}
