using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rendivo.Infrastructure.Outbox;

namespace Rendivo.Infrastructure.Database.Configurations;

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        // Messages are kept for days, not years (OutboxProcessor.Retention), so the table stays small.
        builder.ToTable("OutboxMessages");
        builder.HasKey(message => message.Id);
        builder.Property(message => message.Id).ValueGeneratedNever();
        builder.Property(message => message.Type).HasMaxLength(OutboxMessage.TypeMaxLength);
        builder.Property(message => message.LastError).HasMaxLength(OutboxMessage.LastErrorMaxLength);
        builder.Property(message => message.TraceParent).HasMaxLength(OutboxMessage.TraceParentMaxLength).IsUnicode(false);

        // Senders look for pending messages that are due; the cleanup for processed ones.
        builder.HasIndex(message => message.NextAttemptAtUtc).HasFilter("[Status] = N'Pending'");
        builder.HasIndex(message => message.ProcessedAtUtc).HasFilter("[ProcessedAtUtc] IS NOT NULL");
    }
}
