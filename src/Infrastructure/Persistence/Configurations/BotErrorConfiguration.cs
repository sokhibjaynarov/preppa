using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class BotErrorConfiguration : IEntityTypeConfiguration<BotError>
{
    public void Configure(EntityTypeBuilder<BotError> builder)
    {
        builder.ToTable("bot_errors");
        builder.HasIndex(error => error.CreatedAt);
        builder.HasOne<Cook>().WithMany().HasForeignKey(error => error.CookId);
    }
}
