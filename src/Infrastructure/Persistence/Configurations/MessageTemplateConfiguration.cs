using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class MessageTemplateConfiguration : IEntityTypeConfiguration<MessageTemplate>
{
    public void Configure(EntityTypeBuilder<MessageTemplate> builder)
    {
        builder.ToTable("message_templates");
        builder.HasOne<Cook>().WithMany().HasForeignKey(template => template.CookId);

        // One shared (cook_id NULL) and at most one per-cook text for each key and language.
        builder.HasIndex(template => new { template.Key, template.Lang, template.CookId })
            .IsUnique()
            .AreNullsDistinct(false);
    }
}
