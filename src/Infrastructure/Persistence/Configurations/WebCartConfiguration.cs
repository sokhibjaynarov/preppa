using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class WebCartConfiguration : IEntityTypeConfiguration<WebCart>
{
    public void Configure(EntityTypeBuilder<WebCart> builder)
    {
        builder.ToTable("web_carts");
        builder.Property(cart => cart.Lines).HasColumnType("jsonb");
        builder.HasOne<Cook>().WithMany().HasForeignKey(cart => cart.CookId);
        builder.HasOne<DailyMenu>().WithMany()
            .HasForeignKey(cart => new { cart.MenuId, cart.CookId })
            .HasPrincipalKey(menu => new { menu.Id, menu.CookId });
        builder.HasIndex(cart => cart.Token).IsUnique();

        // One row per visitor's cart: saving it again changes the row (INSERT ... ON CONFLICT).
        builder.HasIndex(cart => new { cart.CookId, cart.ClientRequestId }).IsUnique();
        builder.HasIndex(cart => cart.ExpiresAt);
    }
}

internal sealed class CookSiteDayConfiguration : IEntityTypeConfiguration<CookSiteDay>
{
    public void Configure(EntityTypeBuilder<CookSiteDay> builder)
    {
        builder.ToTable("cook_site_days", table =>
            table.HasCheckConstraint("ck_cook_site_days_non_negative", "visits >= 0 AND carts >= 0 AND carts_opened >= 0"));
        builder.HasOne<Cook>().WithMany().HasForeignKey(day => day.CookId);
        builder.HasIndex(day => new { day.CookId, day.Date }).IsUnique();
    }
}
