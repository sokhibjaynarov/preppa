using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class OrderItemConfiguration : IEntityTypeConfiguration<OrderItem>
{
    public void Configure(EntityTypeBuilder<OrderItem> builder)
    {
        builder.ToTable("order_items", table =>
        {
            table.HasCheckConstraint("ck_order_items_qty_positive", "qty > 0");
            table.HasCheckConstraint("ck_order_items_unit_price_non_negative", "unit_price >= 0");
            table.HasCheckConstraint("ck_order_items_line_total_matches", "line_total = qty * unit_price");
        });
        builder.HasOne<Order>().WithMany()
            .HasForeignKey(item => new { item.OrderId, item.CookId })
            .HasPrincipalKey(order => new { order.Id, order.CookId });
        builder.HasOne<DailyMenuItem>().WithMany()
            .HasForeignKey(item => new { item.MenuItemId, item.CookId })
            .HasPrincipalKey(menuItem => new { menuItem.Id, menuItem.CookId });
    }
}
