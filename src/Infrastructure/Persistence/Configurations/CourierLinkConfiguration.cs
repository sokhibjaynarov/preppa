using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Delivery;
using Oshpazim.Domain.Menus;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class CourierLinkConfiguration : IEntityTypeConfiguration<CourierLink>
{
    public void Configure(EntityTypeBuilder<CourierLink> builder)
    {
        builder.ToTable("courier_links");
        builder.HasAlternateKey(link => new { link.Id, link.CookId });
        builder.HasOne<DailyMenu>().WithMany()
            .HasForeignKey(link => new { link.MenuId, link.CookId })
            .HasPrincipalKey(menu => new { menu.Id, menu.CookId });
        builder.HasIndex(link => link.Token).IsUnique();
    }
}
