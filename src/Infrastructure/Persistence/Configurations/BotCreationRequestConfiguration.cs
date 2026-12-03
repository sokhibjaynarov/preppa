using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class BotCreationRequestConfiguration : IEntityTypeConfiguration<BotCreationRequest>
{
    public void Configure(EntityTypeBuilder<BotCreationRequest> builder)
    {
        builder.ToTable("bot_creation_requests");
        builder.HasOne<Cook>().WithMany().HasForeignKey(request => request.CookId);

        // managed_bot: the creator's open requests.
        builder.HasIndex(request => request.CreatorTelegramId);
    }
}
