using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Users;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users", table =>
        {
            // A phone customer has no Telegram id, but then has a phone. A customer whose data was erased has neither
            // (ForgottenCustomer).
            table.HasCheckConstraint(
                "ck_users_telegram_or_phone", "telegram_user_id IS NOT NULL OR phone IS NOT NULL OR deleted_at IS NOT NULL");

            // E.164 only (PhoneNumber.TryNormalize), so one person's number matches across cooks.
            table.HasCheckConstraint("ck_users_phone_e164", @"phone ~ '^\+[1-9][0-9]{7,14}$'");
        });

        // Unique among Telegram users; any number of phone customers have NULL.
        builder.HasIndex(user => user.TelegramUserId).IsUnique();

        // Profile merge looks up the active phone customers with a verified phone.
        builder.HasIndex(user => user.Phone).HasFilter("telegram_user_id IS NULL AND deleted_at IS NULL");
    }
}
