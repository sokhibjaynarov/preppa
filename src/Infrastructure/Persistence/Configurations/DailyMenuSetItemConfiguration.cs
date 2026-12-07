using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Menus;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class DailyMenuSetItemConfiguration : IEntityTypeConfiguration<DailyMenuSetItem>
{
    public void Configure(EntityTypeBuilder<DailyMenuSetItem> builder)
    {
        builder.ToTable("daily_menu_set_items", table =>
            table.HasCheckConstraint("ck_daily_menu_set_items_qty_range", $"qty BETWEEN 1 AND {DishSet.MaxQty}"));
        builder.HasOne<DailyMenuItem>().WithMany()
            .HasForeignKey(item => new { item.MenuItemId, item.CookId })
            .HasPrincipalKey(menuItem => new { menuItem.Id, menuItem.CookId });
        builder.HasOne<Dish>().WithMany()
            .HasForeignKey(item => new { item.DishId, item.CookId })
            .HasPrincipalKey(dish => new { dish.Id, dish.CookId });
        builder.HasIndex(item => new { item.MenuItemId, item.DishId }).IsUnique();
    }
}
