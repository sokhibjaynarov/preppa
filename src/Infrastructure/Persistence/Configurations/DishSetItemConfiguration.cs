using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Menus;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class DishSetItemConfiguration : IEntityTypeConfiguration<DishSetItem>
{
    public void Configure(EntityTypeBuilder<DishSetItem> builder)
    {
        builder.ToTable("dish_set_items", table =>
            table.HasCheckConstraint("ck_dish_set_items_qty_range", $"qty BETWEEN 1 AND {DishSet.MaxQty}"));
        builder.HasOne<DishSet>().WithMany()
            .HasForeignKey(item => new { item.SetId, item.CookId })
            .HasPrincipalKey(set => new { set.Id, set.CookId });
        builder.HasOne<Dish>().WithMany()
            .HasForeignKey(item => new { item.DishId, item.CookId })
            .HasPrincipalKey(dish => new { dish.Id, dish.CookId });
        builder.HasIndex(item => new { item.SetId, item.DishId }).IsUnique();
    }
}
