using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class CookConfiguration : IEntityTypeConfiguration<Cook>
{
    public void Configure(EntityTypeBuilder<Cook> builder)
    {
        builder.ToTable("cooks");
        builder.HasOne(cook => cook.Owner).WithMany(user => user.OwnedCooks).HasForeignKey(cook => cook.OwnerUserId);
        builder.HasOne<Plan>().WithMany().HasForeignKey(cook => cook.PlanId);
        builder.Property(cook => cook.PaymentDetails).HasColumnType("jsonb");
        builder.HasIndex(cook => cook.ClientRequestId).IsUnique().HasFilter("client_request_id IS NOT NULL");
    }
}
