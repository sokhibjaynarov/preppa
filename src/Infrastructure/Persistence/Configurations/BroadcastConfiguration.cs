using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class BroadcastConfiguration : IEntityTypeConfiguration<Broadcast>
{
    public void Configure(EntityTypeBuilder<Broadcast> builder)
    {
        builder.ToTable("broadcasts", table =>
        {
            table.HasCheckConstraint("ck_broadcasts_sent_count_non_negative", "sent_count >= 0");
            table.HasCheckConstraint("ck_broadcasts_failed_count_non_negative", "failed_count >= 0");
            table.HasCheckConstraint("ck_broadcasts_recipient_count_non_negative", "recipient_count >= 0");
        });
        builder.Property(broadcast => broadcast.Status).HasDefaultValueSql("'draft'");
        builder.Property(broadcast => broadcast.RecipientCount).HasDefaultValue(0);
        builder.Property(broadcast => broadcast.Audience).HasColumnType("jsonb");
        builder.HasOne<AdminUser>().WithMany().HasForeignKey(broadcast => broadcast.CreatedBy).OnDelete(DeleteBehavior.SetNull);
    }
}
