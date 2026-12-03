using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class RegistrationDraftConfiguration : IEntityTypeConfiguration<RegistrationDraft>
{
    public void Configure(EntityTypeBuilder<RegistrationDraft> builder)
    {
        builder.ToTable("cook_registrations", table => table.HasCheckConstraint(
            "ck_cook_registrations_phone_e164", @"phone IS NULL OR phone ~ '^\+[1-9][0-9]{7,14}$'"));

        // No navigation: users carry the tenant filter, this platform table does not.
        builder.HasOne<User>().WithMany().HasForeignKey(draft => draft.UserId);
        builder.HasIndex(draft => draft.UserId).IsUnique();
    }
}
