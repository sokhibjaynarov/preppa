using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class MenuPostConfiguration : IEntityTypeConfiguration<MenuPost>
{
    public void Configure(EntityTypeBuilder<MenuPost> builder)
    {
        builder.ToTable("menu_posts", table =>
            table.HasCheckConstraint(
                "ck_menu_posts_posted_has_message",
                "(status = 'posted') = (message_id IS NOT NULL AND posted_at IS NOT NULL)"));
        builder.HasOne<DailyMenu>().WithMany()
            .HasForeignKey(post => new { post.MenuId, post.CookId })
            .HasPrincipalKey(menu => new { menu.Id, menu.CookId });
        builder.HasOne<TgGroup>().WithMany()
            .HasForeignKey(post => new { post.GroupId, post.CookId })
            .HasPrincipalKey(group => new { group.Id, group.CookId });

        // One target per menu and group: publishing creates them pending, PublishScheduledMenus sends each once.
        builder.HasIndex(post => new { post.MenuId, post.GroupId }).IsUnique();
    }
}
