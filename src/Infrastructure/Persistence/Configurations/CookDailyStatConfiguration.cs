using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Analytics;

namespace Preppa.Infrastructure.Persistence.Configurations;

/// <summary>Read-only mapping; the view's SQL is in the <c>Baseline</c> migration, or in the latest one that recreated it.</summary>
internal sealed class CookDailyStatConfiguration : IEntityTypeConfiguration<CookDailyStat>
{
    public void Configure(EntityTypeBuilder<CookDailyStat> builder)
    {
        builder.HasNoKey().ToView("v_cook_daily_stats");
    }
}
