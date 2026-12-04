using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class GroupOfficeConfiguration : IEntityTypeConfiguration<GroupOffice>
{
    public void Configure(EntityTypeBuilder<GroupOffice> builder)
    {
        builder.ToTable("group_offices");
        builder.HasOne<TgGroup>().WithMany()
            .HasForeignKey(link => new { link.GroupId, link.CookId })
            .HasPrincipalKey(group => new { group.Id, group.CookId });
        builder.HasOne<Office>().WithMany()
            .HasForeignKey(link => new { link.OfficeId, link.CookId })
            .HasPrincipalKey(office => new { office.Id, office.CookId });
        builder.HasIndex(link => new { link.GroupId, link.OfficeId }).IsUnique();
    }
}
