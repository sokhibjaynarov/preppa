using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Platform;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages");
        builder.Property(message => message.Payload).HasColumnType("jsonb");
        builder.Property(message => message.FailureAlert).HasColumnType("jsonb");

        // One alert per event and owner (the deadline summary is several messages; any of them may fail).
        builder.HasIndex(message => new { message.AlertKey, message.ChatId })
            .IsUnique()
            .HasFilter("alert_key IS NOT NULL");

        // The sender's lookup: what is still to be sent, by due time.
        builder.HasIndex(message => message.NextAttemptAt)
            .HasFilter("sent_at IS NULL AND failed_at IS NULL")
            .HasDatabaseName("ix_outbox_messages_pending");

        // The monitoring page's "failed in the last 24 hours".
        builder.HasIndex(message => message.FailedAt)
            .HasFilter("failed_at IS NOT NULL");
    }
}
