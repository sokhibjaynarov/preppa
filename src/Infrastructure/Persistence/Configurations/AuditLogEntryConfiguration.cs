using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Delivery;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class AuditLogEntryConfiguration : IEntityTypeConfiguration<AuditLogEntry>
{
    public void Configure(EntityTypeBuilder<AuditLogEntry> builder)
    {
        builder.ToTable("audit_log", table =>
        {
            // Owner, support and cook actions name the acting user; courier and system actions do not.
            table.HasCheckConstraint(
                "ck_audit_log_actor_user",
                "(actor_type IN ('owner', 'support', 'cook')) = (actor_user_id IS NOT NULL)");

            // A courier action names the link it came through, and only a courier action does.
            table.HasCheckConstraint(
                "ck_audit_log_courier_link",
                "(actor_type = 'courier') = (courier_link_id IS NOT NULL)");

            // Cook and courier actions always change one cook's data.
            table.HasCheckConstraint(
                "ck_audit_log_cook",
                "actor_type NOT IN ('cook', 'courier') OR cook_id IS NOT NULL");
        });
        builder.HasOne<User>().WithMany().HasForeignKey(entry => entry.ActorUserId);
        builder.HasOne<Cook>().WithMany().HasForeignKey(entry => entry.CookId);
        builder.HasOne<Cook>().WithMany().HasForeignKey(entry => entry.ImpersonatingCookId);
        builder.HasOne<CourierLink>().WithMany()
            .HasForeignKey(entry => new { entry.CourierLinkId, entry.CookId })
            .HasPrincipalKey(link => new { link.Id, link.CookId });
        builder.HasIndex(entry => entry.CreatedAt);
        builder.Property(entry => entry.Before).HasColumnType("jsonb");
        builder.Property(entry => entry.After).HasColumnType("jsonb");
    }
}
