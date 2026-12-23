using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;

namespace Preppa.Infrastructure.Persistence.Configurations;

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
        // Named here, or EF takes it away: the unique index starts with cook_id too, but holds only a part of the rows.
        builder.HasIndex(set => set.CookId);
        builder.HasIndex(set => new { set.CookId, set.ClientRequestId })
            .IsUnique()
            .HasFilter("client_request_id IS NOT NULL");
    }
}
