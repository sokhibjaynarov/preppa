using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class OrderItemBonusConfiguration : IEntityTypeConfiguration<OrderItemBonus>
{
    public void Configure(EntityTypeBuilder<OrderItemBonus> builder)
    {
        builder.ToTable("order_item_bonuses", table =>
            table.HasCheckConstraint("ck_order_item_bonuses_name_length", $"char_length(name) BETWEEN 1 AND {BonusItem.MaxName}"));
        builder.HasOne<OrderItem>().WithMany()
            .HasForeignKey(copy => new { copy.OrderItemId, copy.CookId })
            .HasPrincipalKey(item => new { item.Id, item.CookId });
        builder.HasOne<BonusItem>().WithMany()
            .HasForeignKey(copy => new { copy.BonusItemId, copy.CookId })
            .HasPrincipalKey(bonus => new { bonus.Id, bonus.CookId });
        builder.HasIndex(copy => new { copy.OrderItemId, copy.BonusItemId }).IsUnique();
    }
}
