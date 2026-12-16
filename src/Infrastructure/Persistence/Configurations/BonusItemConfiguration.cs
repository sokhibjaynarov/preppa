using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class BonusItemConfiguration : IEntityTypeConfiguration<BonusItem>
{
    public void Configure(EntityTypeBuilder<BonusItem> builder)
    {
        builder.ToTable("bonus_items", table =>
            table.HasCheckConstraint("ck_bonus_items_name_length", $"char_length(name) BETWEEN 1 AND {BonusItem.MaxName}"));
        builder.HasAlternateKey(bonus => new { bonus.Id, bonus.CookId });
        builder.HasOne<Cook>().WithMany().HasForeignKey(bonus => bonus.CookId);
    }
}
