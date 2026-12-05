using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("orders", table =>
        {
            table.HasCheckConstraint("ck_orders_subtotal_non_negative", "subtotal >= 0");
            table.HasCheckConstraint("ck_orders_delivery_fee_non_negative", "delivery_fee >= 0");
            table.HasCheckConstraint("ck_orders_discount_non_negative", "discount >= 0");
            table.HasCheckConstraint("ck_orders_total_non_negative", "total >= 0");
            table.HasCheckConstraint("ck_orders_total_matches_parts", "total = subtotal + delivery_fee - discount");
        });
        builder.Property(order => order.AddressSnapshot).HasColumnType("jsonb");
        builder.HasAlternateKey(order => new { order.Id, order.CookId });
        builder.HasOne<Cook>().WithMany().HasForeignKey(order => order.CookId);
        builder.HasOne<DailyMenu>().WithMany()
            .HasForeignKey(order => new { order.MenuId, order.CookId })
            .HasPrincipalKey(menu => new { menu.Id, menu.CookId });
        builder.HasOne<CookCustomer>().WithMany()
            .HasForeignKey(order => new { order.CookCustomerId, order.CookId })
            .HasPrincipalKey(customer => new { customer.Id, customer.CookId });
        builder.HasOne<Address>().WithMany()
            .HasForeignKey(order => new { order.AddressId, order.CookId })
            .HasPrincipalKey(address => new { address.Id, address.CookId });
        builder.HasOne<User>().WithMany().HasForeignKey(order => order.CreatedBy);

        builder.HasIndex(order => order.ClientRequestId).IsUnique();

        // One order per customer per menu; a cancelled order does not block a new one.
        builder.HasIndex(order => new { order.MenuId, order.CookCustomerId })
            .IsUnique()
            .HasFilter("status <> 'cancelled'");

        builder.HasIndex(order => new { order.CookId, order.CreatedAt });
    }
}
