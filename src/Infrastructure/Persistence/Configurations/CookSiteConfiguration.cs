using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Cooks;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class CookSiteConfiguration : IEntityTypeConfiguration<CookSite>
{
    /// <summary><see cref="SiteSlug.IsValid"/>, for a write past the code.</summary>
    internal const string SlugSql = "slug ~ '^[a-z][a-z0-9-]{1,28}[a-z0-9]$' AND slug NOT LIKE '%--%'";

    public void Configure(EntityTypeBuilder<CookSite> builder)
    {
        builder.ToTable("cook_sites", table =>
        {
            table.HasCheckConstraint("ck_cook_sites_slug", SlugSql);
            table.HasCheckConstraint("ck_cook_sites_instagram", "instagram ~ '^[a-z0-9._]{1,30}$'");
        });
        builder.Property(site => site.Slug).HasMaxLength(SiteSlug.MaxLength);
        builder.Property(site => site.About).HasMaxLength(CookSite.MaxAbout);
        builder.Property(site => site.Instagram).HasMaxLength(InstagramName.MaxLength);
        builder.HasOne<Cook>().WithOne().HasForeignKey<CookSite>(site => site.CookId);
        builder.HasIndex(site => site.CookId).IsUnique();
        builder.HasIndex(site => site.Slug).IsUnique();
    }
}

internal sealed class CookSiteOldSlugConfiguration : IEntityTypeConfiguration<CookSiteOldSlug>
{
    public void Configure(EntityTypeBuilder<CookSiteOldSlug> builder)
    {
        builder.ToTable("cook_site_old_slugs", table =>
            table.HasCheckConstraint("ck_cook_site_old_slugs_slug", CookSiteConfiguration.SlugSql));
        builder.Property(old => old.Slug).HasMaxLength(SiteSlug.MaxLength);
        builder.HasOne<Cook>().WithMany().HasForeignKey(old => old.CookId);
        builder.HasIndex(old => old.Slug).IsUnique();
    }
}
