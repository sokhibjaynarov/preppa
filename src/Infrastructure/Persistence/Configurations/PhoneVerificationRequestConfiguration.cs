using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class PhoneVerificationRequestConfiguration : IEntityTypeConfiguration<PhoneVerificationRequest>
{
    public void Configure(EntityTypeBuilder<PhoneVerificationRequest> builder)
    {
        builder.ToTable("phone_verification_requests");
        builder.HasOne(request => request.User).WithMany().HasForeignKey(request => request.UserId);

        // One request per user and bot: starting again resets it (INSERT ... ON CONFLICT).
        builder.HasIndex(request => new { request.UserId, request.BotId }).IsUnique();
    }
}
