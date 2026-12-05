using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {
        // Balance = SUM(amount): a charge is debt (negative), a payment pays it (positive), a refund gives back what an order
        // had paid over its total (negative). Never above zero: there is no customer credit (step 10).
        builder.ToTable("ledger_entries", table => table.HasCheckConstraint(
            "ck_ledger_entries_amount_sign",
            "(type = 'order_charge' AND amount < 0) OR (type = 'payment' AND amount > 0)"
            + " OR (type = 'adjustment' AND amount <> 0)"
            + " OR (type = 'refund' AND amount < 0 AND order_id IS NOT NULL)"));
        builder.HasOne<Cook>().WithMany().HasForeignKey(entry => entry.CookId);

        // The composite FK index (cook_customer_id, cook_id) is the SPEC index on cook_customer_id.
        builder.HasOne<CookCustomer>().WithMany()
            .HasForeignKey(entry => new { entry.CookCustomerId, entry.CookId })
            .HasPrincipalKey(customer => new { customer.Id, customer.CookId });
        builder.HasOne<Order>().WithMany()
            .HasForeignKey(entry => new { entry.OrderId, entry.CookId })
            .HasPrincipalKey(order => new { order.Id, order.CookId });
        builder.HasOne<Payment>().WithMany()
            .HasForeignKey(entry => new { entry.PaymentId, entry.CookId })
            .HasPrincipalKey(payment => new { payment.Id, payment.CookId });
        builder.HasOne<User>().WithMany().HasForeignKey(entry => entry.CreatedBy);

        // Last line of defence against a second close: one charge per order. A payment may be split over orders and an
        // order paid in parts (step 10), so a payment has one entry per order it covers; a double "To'landi" is stopped
        // by the order lock and the remaining-amount check (CustomerPayments, OrderPayments).
        builder.HasIndex(entry => entry.OrderId, "ix_ledger_entries_order_charge")
            .IsUnique()
            .HasFilter("type = 'order_charge'")
            .HasDatabaseName("ix_ledger_entries_order_charge");
        builder.HasIndex(entry => new { entry.PaymentId, entry.OrderId }, "ix_ledger_entries_payment_order")
            .IsUnique()
            .HasFilter("type = 'payment' AND order_id IS NOT NULL")
            .HasDatabaseName("ix_ledger_entries_payment_order");

        // Step 12: the cook's reports read a cook's payments and refunds over a period (CookReports).
        builder.HasIndex(entry => new { entry.CookId, entry.CreatedAt }, "ix_ledger_entries_cook_money")
            .HasFilter("type IN ('payment', 'refund')")
            .HasDatabaseName("ix_ledger_entries_cook_money");

        // The partial index above starts with cook_id, which would make EF drop the foreign key's own index; a partial
        // index does not serve the foreign key (charges and adjustments too), so it is kept explicitly.
        builder.HasIndex(entry => entry.CookId, "ix_ledger_entries_cook_id").HasDatabaseName("ix_ledger_entries_cook_id");
    }
}
