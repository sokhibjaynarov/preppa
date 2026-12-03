using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class TgGroupConfiguration : IEntityTypeConfiguration<TgGroup>
{
    public void Configure(EntityTypeBuilder<TgGroup> builder)
    {
        builder.ToTable("tg_groups");
        builder.HasAlternateKey(group => new { group.Id, group.CookId });
        builder.HasOne<Cook>().WithMany().HasForeignKey(group => group.CookId);
        builder.HasOne<CookBot>().WithMany()
            .HasForeignKey(group => new { group.CookBotId, group.CookId })
            .HasPrincipalKey(bot => new { bot.Id, bot.CookId });
        builder.HasIndex(group => new { group.CookBotId, group.ChatId }).IsUnique();
    }
}
