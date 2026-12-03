using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class DailyMenuConfiguration : IEntityTypeConfiguration<DailyMenu>
{
    public void Configure(EntityTypeBuilder<DailyMenu> builder)
    {
        builder.ToTable("daily_menus", table =>
            table.HasCheckConstraint("ck_daily_menus_close_failures_non_negative", "close_failures >= 0"));
        builder.HasAlternateKey(menu => new { menu.Id, menu.CookId });
        builder.HasOne<Cook>().WithMany().HasForeignKey(menu => menu.CookId);

        // CloseDeadlines and PublishScheduledMenus scan by status and deadline.
        builder.HasIndex(menu => new { menu.Status, menu.DeadlineAt });

        // One menu per cook per day; a cancelled menu does not block a new one.
        builder.HasIndex(menu => new { menu.CookId, menu.Date })
            .IsUnique()
            .HasFilter("status <> 'cancelled'");
    }
}
