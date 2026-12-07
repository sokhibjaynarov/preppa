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

        // One managed bot per cook: a second managed_bot update for the same cook cannot link another bot.
        builder.HasIndex(bot => bot.CookId).IsUnique();

        // xmin as the concurrency token: the set-up worker and a token refresh never overwrite each other's save.
        builder.Property(bot => bot.Version).IsRowVersion();

        // Existing bots start without access: the cook has to press Start in their own bot first.
        builder.Property(bot => bot.CookChatAccess).HasDefaultValue(false);
    }
}
