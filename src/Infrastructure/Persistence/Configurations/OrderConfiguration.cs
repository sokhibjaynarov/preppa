using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Domain.Users;

namespace Preppa.Infrastructure.Persistence.Configurations;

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

            // 19-qadam: a pickup order has no address and no fee; only a taxi order may leave the driver to the customer.
            table.HasCheckConstraint("ck_orders_pickup_no_address", "(fulfillment = 'pickup') = (address_id IS NULL)");
            table.HasCheckConstraint("ck_orders_pickup_no_fee", "fulfillment <> 'pickup' OR delivery_fee = 0");
            table.HasCheckConstraint("ck_orders_driver_taxi_only", "NOT customer_pays_driver OR (fulfillment = 'taxi' AND delivery_fee = 0)");
            table.HasCheckConstraint("ck_orders_ready_pickup_only", "ready_at IS NULL OR fulfillment = 'pickup'");
            table.HasCheckConstraint("ck_orders_delivery_km_range", "delivery_km IS NULL OR delivery_km >= 0");
        });
        builder.Property(order => order.DeliveryKm).HasPrecision(5, 1);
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

        // The foreign key's own index (every order of a menu, cancelled ones too). Written out because the named one below
        // on the same columns would take its place.
        builder.HasIndex(order => new { order.MenuId, order.CookId });

        // The live orders of a menu with everything the statistics add up: v_cook_daily_stats (refreshed every 5 minutes)
        // and the customer list read this index alone instead of the whole table (audit 2026-12-22: 1.8 million orders,
        // 15 s → 1 s).
        builder.HasIndex(order => new { order.MenuId, order.CookId }, "LiveMenuTotals")
            .IncludeProperties(order => new { order.CookCustomerId, order.Total })
            .HasFilter("status <> 'cancelled'")
            .HasDatabaseName("ix_orders_live_menu_totals");
    }
}
