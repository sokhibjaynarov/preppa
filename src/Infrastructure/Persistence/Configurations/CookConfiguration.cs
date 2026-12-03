using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class CookConfiguration : IEntityTypeConfiguration<Cook>
{
    public void Configure(EntityTypeBuilder<Cook> builder)
    {
        builder.ToTable("cooks");
        builder.HasOne(cook => cook.Owner).WithMany(user => user.OwnedCooks).HasForeignKey(cook => cook.OwnerUserId);
        builder.HasOne<Plan>().WithMany().HasForeignKey(cook => cook.PlanId);
        builder.Property(cook => cook.PaymentDetails).HasColumnType("jsonb");
    }
}
