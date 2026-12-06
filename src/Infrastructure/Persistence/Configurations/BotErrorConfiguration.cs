using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class BotErrorConfiguration : IEntityTypeConfiguration<BotError>
{
    public void Configure(EntityTypeBuilder<BotError> builder)
    {
        builder.ToTable("bot_errors");
        builder.HasIndex(error => error.CreatedAt);
        builder.HasOne<Cook>().WithMany().HasForeignKey(error => error.CookId);
    }
}
