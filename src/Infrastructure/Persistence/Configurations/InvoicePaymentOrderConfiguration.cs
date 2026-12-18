using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class InvoicePaymentOrderConfiguration : IEntityTypeConfiguration<InvoicePaymentOrder>
{
    public void Configure(EntityTypeBuilder<InvoicePaymentOrder> builder)
    {
        builder.ToTable("invoice_payment_orders", table =>
        {
            table.HasCheckConstraint("ck_invoice_payment_orders_amount_positive", "amount > 0");
            table.HasCheckConstraint("ck_invoice_payment_orders_attempt_non_negative", "attempt >= 0");
        });
        builder.Property(order => order.ExternalId).HasMaxLength(100);

        builder.HasOne<Cook>().WithMany().HasForeignKey(order => order.CookId);
        builder.HasOne<Invoice>().WithMany()
            .HasForeignKey(order => new { order.InvoiceId, order.CookId })
            .HasPrincipalKey(invoice => new { invoice.Id, invoice.CookId });

        // One live WLCM order per invoice: every app link of the invoice points at it, so WLCM refuses a second payment.
        // Finished orders (paid, unapplied, cancelled, failed, unknown) stay out, so a late payment on one never collides.
        builder.HasIndex(order => order.InvoiceId, "ux_invoice_payment_orders_live")
            .IsUnique()
            .HasFilter("status IN ('creating', 'open')")
            .HasDatabaseName("ux_invoice_payment_orders_live");

        // external_id is unique within the WLCM partner forever; the webhook finds the row by WLCM's order id.
        builder.HasIndex(order => order.ExternalId).IsUnique();
        builder.HasIndex(order => order.WlcmOrderId).IsUnique();
    }
}
