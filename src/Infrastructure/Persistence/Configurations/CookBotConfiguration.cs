using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class CookBotConfiguration : IEntityTypeConfiguration<CookBot>
{
    public void Configure(EntityTypeBuilder<CookBot> builder)
    {
        builder.ToTable("cook_bots");
        builder.HasAlternateKey(bot => new { bot.Id, bot.CookId });
        builder.HasOne<Cook>().WithMany().HasForeignKey(bot => bot.CookId);
        builder.HasIndex(bot => bot.BotId).IsUnique();
    }
}
