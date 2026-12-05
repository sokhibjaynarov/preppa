using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class GroupAddressConfiguration : IEntityTypeConfiguration<GroupAddress>
{
    public void Configure(EntityTypeBuilder<GroupAddress> builder)
    {
        builder.ToTable("group_addresses");
        builder.HasOne<TgGroup>().WithMany()
            .HasForeignKey(link => new { link.GroupId, link.CookId })
            .HasPrincipalKey(group => new { group.Id, group.CookId });
        builder.HasOne<Address>().WithMany()
            .HasForeignKey(link => new { link.AddressId, link.CookId })
            .HasPrincipalKey(address => new { address.Id, address.CookId });
        builder.HasIndex(link => new { link.GroupId, link.AddressId }).IsUnique();
    }
}
