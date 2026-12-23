using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;

namespace Preppa.Infrastructure.Persistence.Configurations;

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
        // Named here, or EF takes it away: the unique index starts with cook_id too, but holds only a part of the rows.
        builder.HasIndex(dish => dish.CookId);
        builder.HasIndex(dish => new { dish.CookId, dish.ClientRequestId })
            .IsUnique()
            .HasFilter("client_request_id IS NOT NULL");
    }
}
