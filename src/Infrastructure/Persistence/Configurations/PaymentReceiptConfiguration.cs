using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class PaymentReceiptConfiguration : IEntityTypeConfiguration<PaymentReceipt>
{
    public void Configure(EntityTypeBuilder<PaymentReceipt> builder)
    {
        builder.ToTable("payment_receipts", table =>
        {
            table.HasCheckConstraint(
                "ck_payment_receipts_confirmed_amount",
                "(status = 'confirmed') = (confirmed_amount IS NOT NULL)");
            table.HasCheckConstraint("ck_payment_receipts_amounts_non_negative", "amount_at_upload >= 0 AND (confirmed_amount IS NULL OR confirmed_amount >= 0)");
            table.HasCheckConstraint("ck_payment_receipts_size_positive", "size_bytes > 0");
        });
        builder.Property(receipt => receipt.CardLast4).HasMaxLength(4);
        builder.Property(receipt => receipt.CardHolder).HasMaxLength(PaymentCard.MaxHolder);
        builder.Property(receipt => receipt.RejectReason).HasMaxLength(PaymentReceipt.MaxRejectReason);
        builder.Property(receipt => receipt.ObjectKey).HasMaxLength(100);
        builder.Property(receipt => receipt.KeyId).HasMaxLength(32);

        builder.HasOne<Cook>().WithMany().HasForeignKey(receipt => receipt.CookId);
        builder.HasOne<CookCustomer>().WithMany()
            .HasForeignKey(receipt => new { receipt.CookCustomerId, receipt.CookId })
            .HasPrincipalKey(customer => new { customer.Id, customer.CookId });
        builder.HasOne<Order>().WithMany()
            .HasForeignKey(receipt => new { receipt.OrderId, receipt.CookId })
            .HasPrincipalKey(order => new { order.Id, order.CookId });
        builder.HasOne<Payment>().WithMany()
            .HasForeignKey(receipt => new { receipt.PaymentId, receipt.CookId })
            .HasPrincipalKey(payment => new { payment.Id, payment.CookId });
        builder.HasOne<User>().WithMany().HasForeignKey(receipt => receipt.UploadedBy);
        builder.HasOne<User>().WithMany().HasForeignKey(receipt => receipt.DecidedBy);

        // One live receipt per order: a second upload while one is pending or confirmed is refused (also by the database).
        // An order's receipts (attempt count, review screen) use the (order_id, cook_id) foreign key's index.
        builder.HasIndex(receipt => receipt.OrderId, "ux_payment_receipts_live_order")
            .IsUnique()
            .HasFilter("status IN ('pending', 'confirmed')")
            .HasDatabaseName("ux_payment_receipts_live_order");

        // A repeated upload (double tap, retry) finds the first receipt.
        builder.HasIndex(receipt => new { receipt.CookId, receipt.ClientRequestId }).IsUnique();
        builder.HasIndex(receipt => receipt.ObjectKey).IsUnique();

        // PurgeExpiredReceipts: the oldest first.
        builder.HasIndex(receipt => receipt.CreatedAt);
    }
}

internal sealed class ReceiptDeletionConfiguration : IEntityTypeConfiguration<ReceiptDeletion>
{
    public void Configure(EntityTypeBuilder<ReceiptDeletion> builder)
    {
        builder.ToTable("receipt_deletions");
        builder.Property(deletion => deletion.ObjectKey).HasMaxLength(100);
        builder.Property(deletion => deletion.NextAttemptAt).HasDefaultValueSql("now()");
        builder.HasIndex(deletion => deletion.ObjectKey).IsUnique();
        builder.HasIndex(deletion => deletion.NextAttemptAt);
    }
}
