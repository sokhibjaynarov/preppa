using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Menus;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class MenuItemBonusConfiguration : IEntityTypeConfiguration<MenuItemBonus>
{
    public void Configure(EntityTypeBuilder<MenuItemBonus> builder)
    {
        builder.ToTable("menu_item_bonuses", table =>
            table.HasCheckConstraint("ck_menu_item_bonuses_position_range", $"position BETWEEN 0 AND {BonusItem.MaxPerItem - 1}"));
        // Cascade, not Restrict: a rollback runs the previous release on this schema, and that release deletes menu rows
        // (draft edits) without knowing this table (CLAUDE.md "Migrations are backward compatible").
        builder.HasOne<DailyMenuItem>().WithMany()
            .HasForeignKey(link => new { link.MenuItemId, link.CookId })
            .HasPrincipalKey(menuItem => new { menuItem.Id, menuItem.CookId })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<BonusItem>().WithMany()
            .HasForeignKey(link => new { link.BonusItemId, link.CookId })
            .HasPrincipalKey(bonus => new { bonus.Id, bonus.CookId });
        builder.HasIndex(link => new { link.MenuItemId, link.BonusItemId }).IsUnique();
    }
}
