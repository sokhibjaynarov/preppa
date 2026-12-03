using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class AnalyticsEventConfiguration : IEntityTypeConfiguration<AnalyticsEvent>
{
    public void Configure(EntityTypeBuilder<AnalyticsEvent> builder)
    {
        builder.ToTable("events");
        builder.HasOne<Cook>().WithMany().HasForeignKey(analyticsEvent => analyticsEvent.CookId);
        builder.HasOne<User>().WithMany().HasForeignKey(analyticsEvent => analyticsEvent.UserId);
        builder.Property(analyticsEvent => analyticsEvent.Payload).HasColumnType("jsonb");
        builder.HasIndex(analyticsEvent => new { analyticsEvent.CookId, analyticsEvent.CreatedAt });
    }
}
