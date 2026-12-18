using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Platform;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        builder.ToTable("invoices", table =>
        {
            table.HasCheckConstraint("ck_invoices_amount_non_negative", "amount >= 0");
            table.HasCheckConstraint("ck_invoices_period_order", "period_end > period_start");
            table.HasCheckConstraint("ck_invoices_monthly_price_non_negative", "monthly_price >= 0");
            table.HasCheckConstraint("ck_invoices_per_order_price_non_negative", "per_order_price >= 0");
            table.HasCheckConstraint("ck_invoices_order_count_non_negative", "order_count >= 0");

            // Paid: when and how; pending or cancelled: neither (no half-paid invoice).
            table.HasCheckConstraint(
                "ck_invoices_paid_consistent",
                "(status = 'paid') = (paid_at IS NOT NULL) AND (status = 'paid') = (method IS NOT NULL)");
        });
        builder.HasOne<Cook>().WithMany().HasForeignKey(invoice => invoice.CookId);
        builder.HasOne<Plan>().WithMany().HasForeignKey(invoice => invoice.PlanId);

        // Step 19c: the cook's WLCM orders reference (id, cook_id), so an order never points at another cook's invoice.
        builder.HasAlternateKey(invoice => new { invoice.Id, invoice.CookId });

        // Overdue invoices (dashboard, TrialAndDueChecks), by due time.
        builder.HasIndex(invoice => invoice.DueAt).HasFilter("status = 'pending'");

        // GenerateInvoices may run twice: one invoice per cook and period.
        builder.HasIndex(invoice => new { invoice.CookId, invoice.PeriodStart }).IsUnique();
    }
}
