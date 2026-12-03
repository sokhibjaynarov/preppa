using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        builder.ToTable("invoices", table =>
        {
            table.HasCheckConstraint("ck_invoices_amount_non_negative", "amount >= 0");
            table.HasCheckConstraint("ck_invoices_period_order", "period_end > period_start");
        });
        builder.HasOne<Cook>().WithMany().HasForeignKey(invoice => invoice.CookId);

        // GenerateInvoices may run twice: one invoice per cook and period.
        builder.HasIndex(invoice => new { invoice.CookId, invoice.PeriodStart }).IsUnique();
    }
}
