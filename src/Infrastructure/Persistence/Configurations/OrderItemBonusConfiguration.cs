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
        // Cascade, not Restrict: a rollback runs the previous release on this schema, and that release replaces order lines
        // (order edits) without knowing this table (CLAUDE.md "Migrations are backward compatible").
        builder.HasOne<OrderItem>().WithMany()
            .HasForeignKey(copy => new { copy.OrderItemId, copy.CookId })
            .HasPrincipalKey(item => new { item.Id, item.CookId })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<BonusItem>().WithMany()
            .HasForeignKey(copy => new { copy.BonusItemId, copy.CookId })
            .HasPrincipalKey(bonus => new { bonus.Id, bonus.CookId });
        builder.HasIndex(copy => new { copy.OrderItemId, copy.BonusItemId }).IsUnique();
    }
}
