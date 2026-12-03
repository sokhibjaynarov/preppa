using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class GroupLinkTokenConfiguration : IEntityTypeConfiguration<GroupLinkToken>
{
    public void Configure(EntityTypeBuilder<GroupLinkToken> builder)
    {
        builder.ToTable("group_link_tokens");
        builder.HasOne<Cook>().WithMany().HasForeignKey(token => token.CookId);
        builder.HasIndex(token => token.Token).IsUnique();
    }
}
