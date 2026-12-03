using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class OfficeConfiguration : IEntityTypeConfiguration<Office>
{
    public void Configure(EntityTypeBuilder<Office> builder)
    {
        builder.ToTable("offices", table =>
            table.HasCheckConstraint("ck_offices_delivery_fee_non_negative", "delivery_fee >= 0"));
        builder.HasAlternateKey(office => new { office.Id, office.CookId });
        builder.HasOne<Cook>().WithMany().HasForeignKey(office => office.CookId);
    }
}
