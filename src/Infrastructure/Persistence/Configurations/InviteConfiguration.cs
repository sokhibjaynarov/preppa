using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class InviteConfiguration : IEntityTypeConfiguration<Invite>
{
    public void Configure(EntityTypeBuilder<Invite> builder)
    {
        builder.ToTable("invites");
        builder.HasIndex(invite => invite.Token).IsUnique();
        builder.HasOne<User>().WithMany().HasForeignKey(invite => invite.CreatedBy);
        builder.HasOne<User>().WithMany().HasForeignKey(invite => invite.UsedBy);
    }
}
