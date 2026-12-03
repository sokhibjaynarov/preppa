using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Delivery;
using Oshpazim.Domain.Menus;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class CourierLinkConfiguration : IEntityTypeConfiguration<CourierLink>
{
    public void Configure(EntityTypeBuilder<CourierLink> builder)
    {
        // A link is never deleted (payments keep pointing at it); revoking clears the token.
        builder.ToTable("courier_links", table =>
            table.HasCheckConstraint("ck_courier_links_token_or_revoked", "(token IS NULL) = (revoked_at IS NOT NULL)"));
        builder.HasAlternateKey(link => new { link.Id, link.CookId });
        builder.HasOne<DailyMenu>().WithMany()
            .HasForeignKey(link => new { link.MenuId, link.CookId })
            .HasPrincipalKey(menu => new { menu.Id, menu.CookId });
        builder.HasIndex(link => link.Token).IsUnique();
    }
}
