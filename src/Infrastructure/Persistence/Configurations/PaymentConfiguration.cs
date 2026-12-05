using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Delivery;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments", table =>
        {
            table.HasCheckConstraint("ck_payments_amount_positive", "amount > 0");

            // Step 13: only a courier enters an unconfirmed payment, always for one order through its link.
            table.HasCheckConstraint(
                "ck_payments_pending_courier",
                "status <> 'pending' OR (courier_link_id IS NOT NULL AND order_id IS NOT NULL)");
        });
        builder.HasAlternateKey(payment => new { payment.Id, payment.CookId });
        builder.HasOne<Cook>().WithMany().HasForeignKey(payment => payment.CookId);
        builder.HasOne<CookCustomer>().WithMany()
            .HasForeignKey(payment => new { payment.CookCustomerId, payment.CookId })
            .HasPrincipalKey(customer => new { customer.Id, customer.CookId });
        builder.HasOne<CourierLink>().WithMany()
            .HasForeignKey(payment => new { payment.CourierLinkId, payment.CookId })
            .HasPrincipalKey(link => new { link.Id, link.CookId });
        builder.HasOne<User>().WithMany().HasForeignKey(payment => payment.CreatedBy);
        builder.HasOne<Order>().WithMany()
            .HasForeignKey(payment => new { payment.OrderId, payment.CookId })
            .HasPrincipalKey(order => new { order.Id, order.CookId });

        // Step 13: one courier-entered (pending) payment per order; the courier's correction updates it.
        builder.HasIndex(payment => payment.OrderId)
            .IsUnique()
            .HasFilter("status = 'pending'")
            .HasDatabaseName("ux_payments_pending_order");

        // Step 10: a repeated "To'lovni belgilash" (double tap, retry) finds the first payment instead of adding one.
        builder.HasIndex(payment => new { payment.CookId, payment.ClientRequestId })
            .IsUnique()
            .HasFilter("client_request_id IS NOT NULL");

        // The customer card's payment history, newest first.
        builder.HasIndex(payment => new { payment.CookCustomerId, payment.CreatedAt });
    }
}
