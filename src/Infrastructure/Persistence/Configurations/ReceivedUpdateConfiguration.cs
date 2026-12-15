using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Platform;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class ReceivedUpdateConfiguration : IEntityTypeConfiguration<ReceivedUpdate>
{
    public void Configure(EntityTypeBuilder<ReceivedUpdate> builder)
    {
        builder.ToTable("telegram_updates");
        builder.HasKey(update => new { update.BotId, update.UpdateId });
        // Retention deletes by age.
        builder.HasIndex(update => update.CreatedAt);
    }
}
