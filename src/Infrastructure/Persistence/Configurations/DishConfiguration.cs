using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class DishConfiguration : IEntityTypeConfiguration<Dish>
{
    public void Configure(EntityTypeBuilder<Dish> builder)
    {
        builder.ToTable("dishes", table =>
        {
            table.HasCheckConstraint("ck_dishes_price_non_negative", "price >= 0");
            table.HasCheckConstraint("ck_dishes_default_limit_positive", "default_limit > 0");
        });
        builder.HasAlternateKey(dish => new { dish.Id, dish.CookId });
        builder.HasOne<Cook>().WithMany().HasForeignKey(dish => dish.CookId);
    }
}
