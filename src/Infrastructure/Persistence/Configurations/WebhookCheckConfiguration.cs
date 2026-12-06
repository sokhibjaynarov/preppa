using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class WebhookCheckConfiguration : IEntityTypeConfiguration<WebhookCheck>
{
    public void Configure(EntityTypeBuilder<WebhookCheck> builder)
    {
        builder.ToTable("webhook_checks", table =>
            table.HasCheckConstraint("ck_webhook_checks_pending_non_negative", "pending_update_count >= 0"));
        builder.HasKey(check => check.BotId);
        builder.Property(check => check.BotId).ValueGeneratedNever();
        builder.HasOne<Cook>().WithMany().HasForeignKey(check => check.CookId);
    }
}
