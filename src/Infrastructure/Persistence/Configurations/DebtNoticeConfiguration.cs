using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class DebtNoticeConfiguration : IEntityTypeConfiguration<DebtNotice>
{
    public void Configure(EntityTypeBuilder<DebtNotice> builder)
    {
        builder.ToTable("debt_notices");
        builder.HasOne<Cook>().WithMany().HasForeignKey(notice => notice.CookId);
        builder.HasOne<CookCustomer>().WithMany()
            .HasForeignKey(notice => new { notice.CookCustomerId, notice.CookId })
            .HasPrincipalKey(customer => new { customer.Id, customer.CookId });

        // Once per customer and week (weekly) or per request (statement): INSERT ... ON CONFLICT DO NOTHING.
        builder.HasIndex(notice => new { notice.CookCustomerId, notice.Kind, notice.NoticeKey }).IsUnique();
    }
}
