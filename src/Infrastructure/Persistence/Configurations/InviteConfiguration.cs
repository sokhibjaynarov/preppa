using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class InviteConfiguration : IEntityTypeConfiguration<Invite>
{
    public void Configure(EntityTypeBuilder<Invite> builder)
    {
        builder.ToTable("invites", table =>
        {
            // A handover link always names its cook; the other invites never do.
            table.HasCheckConstraint("ck_invites_cook_id", "(type = 'cook_handover') = (cook_id IS NOT NULL)");
            table.HasCheckConstraint(
                "ck_invites_expected_phone",
                @"expected_phone IS NULL OR (type = 'cook_handover' AND expected_phone ~ '^\+[1-9][0-9]{7,14}$')");
        });
        builder.HasIndex(invite => invite.Token).IsUnique();
        builder.HasOne<User>().WithMany().HasForeignKey(invite => invite.CreatedBy);
        builder.HasOne<User>().WithMany().HasForeignKey(invite => invite.UsedBy);

        // No navigation: cooks carry the tenant filter, this platform table does not.
        builder.HasOne<Cook>().WithMany().HasForeignKey(invite => invite.CookId);

        // One open handover link per cook: a new one deletes the old one in the same transaction.
        builder.HasIndex(invite => invite.CookId)
            .HasDatabaseName("ux_invites_open_handover")
            .IsUnique()
            .HasFilter("type = 'cook_handover' AND used_at IS NULL");
    }
}
