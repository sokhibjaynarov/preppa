using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class MenuPostConfiguration : IEntityTypeConfiguration<MenuPost>
{
    public void Configure(EntityTypeBuilder<MenuPost> builder)
    {
        builder.ToTable("menu_posts");
        builder.HasOne<DailyMenu>().WithMany()
            .HasForeignKey(post => new { post.MenuId, post.CookId })
            .HasPrincipalKey(menu => new { menu.Id, menu.CookId });
        builder.HasOne<TgGroup>().WithMany()
            .HasForeignKey(post => new { post.GroupId, post.CookId })
            .HasPrincipalKey(group => new { group.Id, group.CookId });

        // PublishScheduledMenus: one post per menu and group, never sent twice.
        builder.HasIndex(post => new { post.MenuId, post.GroupId }).IsUnique();
    }
}
