using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        // A phone customer has no Telegram id, but then has a phone.
        builder.ToTable("users", table =>
            table.HasCheckConstraint("ck_users_telegram_or_phone", "telegram_user_id IS NOT NULL OR phone IS NOT NULL"));

        // Unique among Telegram users; any number of phone customers have NULL.
        builder.HasIndex(user => user.TelegramUserId).IsUnique();
    }
}
