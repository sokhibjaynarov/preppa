using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class DishSetConfiguration : IEntityTypeConfiguration<DishSet>
{
    public void Configure(EntityTypeBuilder<DishSet> builder)
    {
        builder.ToTable("dish_sets", table =>
        {
            table.HasCheckConstraint("ck_dish_sets_price_positive", "price >= 1");
            table.HasCheckConstraint("ck_dish_sets_default_limit_positive", "default_limit > 0");
            table.HasCheckConstraint("ck_dish_sets_name_length", $"char_length(name) BETWEEN 1 AND {DishSet.MaxName}");
        });
        builder.HasAlternateKey(set => new { set.Id, set.CookId });
        builder.HasOne<Cook>().WithMany().HasForeignKey(set => set.CookId);
    }
}
