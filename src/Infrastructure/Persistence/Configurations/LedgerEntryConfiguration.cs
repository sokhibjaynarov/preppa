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
        // Balance = SUM(amount): a charge is debt (negative), a payment is credit (positive).
        builder.ToTable("ledger_entries", table => table.HasCheckConstraint(
            "ck_ledger_entries_amount_sign",
            "(type = 'order_charge' AND amount < 0) OR (type = 'payment' AND amount > 0)"
            + " OR (type = 'adjustment' AND amount <> 0)"));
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

        // Last line of defence against a second close or a double "To'landi": one charge and one payment per order.
        builder.HasIndex(entry => entry.OrderId, "ix_ledger_entries_order_charge")
            .IsUnique()
            .HasFilter("type = 'order_charge'")
            .HasDatabaseName("ix_ledger_entries_order_charge");
        builder.HasIndex(entry => entry.OrderId, "ix_ledger_entries_order_payment")
            .IsUnique()
            .HasFilter("type = 'payment' AND order_id IS NOT NULL")
            .HasDatabaseName("ix_ledger_entries_order_payment");
    }
}
