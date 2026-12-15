using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class ImpersonationSessionConfiguration : IEntityTypeConfiguration<ImpersonationSession>
{
    public void Configure(EntityTypeBuilder<ImpersonationSession> builder)
    {
        builder.ToTable("impersonation_sessions", table =>
        {
            table.HasCheckConstraint("ck_impersonation_sessions_reason_length", "length(reason) BETWEEN 3 AND 500");
        });
        builder.HasOne<AdminUser>().WithMany().HasForeignKey(session => session.AdminUserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Cook>().WithMany().HasForeignKey(session => session.CookId);
        builder.HasIndex(session => session.CodeHash).IsUnique();
    }
}
