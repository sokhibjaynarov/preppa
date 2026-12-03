using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class CookBotSetupStepConfiguration : IEntityTypeConfiguration<CookBotSetupStep>
{
    public void Configure(EntityTypeBuilder<CookBotSetupStep> builder)
    {
        builder.ToTable("cook_bot_setup_steps");
        builder.HasOne<Cook>().WithMany().HasForeignKey(step => step.CookId);
        builder.HasOne<CookBot>().WithMany()
            .HasForeignKey(step => new { step.CookBotId, step.CookId })
            .HasPrincipalKey(bot => new { bot.Id, bot.CookId });
        builder.HasIndex(step => new { step.CookBotId, step.Kind }).IsUnique();
    }
}
