using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Menus;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class DailyMenuItemConfiguration : IEntityTypeConfiguration<DailyMenuItem>
{
    public void Configure(EntityTypeBuilder<DailyMenuItem> builder)
    {
        builder.ToTable("daily_menu_items", table =>
        {
            table.HasCheckConstraint("ck_daily_menu_items_price_non_negative", "price >= 0");
            table.HasCheckConstraint("ck_daily_menu_items_portion_limit_positive", "portion_limit > 0");

            // Safety net under the atomic portion UPDATE: never sell more than the limit.
            table.HasCheckConstraint(
                "ck_daily_menu_items_sold_count_within_limit",
                "sold_count >= 0 AND (portion_limit IS NULL OR sold_count <= portion_limit)");

            // Step 17: a row is a dish or a set, never both or neither.
            table.HasCheckConstraint("ck_daily_menu_items_dish_or_set", "(dish_id IS NULL) <> (set_id IS NULL)");
        });
        // Sentinel true: EF sends an explicit false (a hidden row); true is left to the column default.
        builder.Property(item => item.Listed).HasDefaultValue(true).HasSentinel(true);
        builder.HasAlternateKey(item => new { item.Id, item.CookId });
        builder.HasOne<DailyMenu>().WithMany()
            .HasForeignKey(item => new { item.MenuId, item.CookId })
            .HasPrincipalKey(menu => new { menu.Id, menu.CookId });
        builder.HasOne<Dish>().WithMany()
            .HasForeignKey(item => new { item.DishId, item.CookId })
            .HasPrincipalKey(dish => new { dish.Id, dish.CookId });
        builder.HasOne<DishSet>().WithMany()
            .HasForeignKey(item => new { item.SetId, item.CookId })
            .HasPrincipalKey(set => new { set.Id, set.CookId });

        // One row per dish and per set on a menu: a hidden portion row is promoted in place, never duplicated.
        builder.HasIndex(item => new { item.MenuId, item.DishId }).IsUnique().HasFilter("dish_id IS NOT NULL");
        builder.HasIndex(item => new { item.MenuId, item.SetId }).IsUnique().HasFilter("set_id IS NOT NULL");
    }
}
