using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Platform;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class PlanConfiguration : IEntityTypeConfiguration<Plan>
{
    public void Configure(EntityTypeBuilder<Plan> builder)
    {
        builder.ToTable("plans", table =>
        {
            table.HasCheckConstraint("ck_plans_monthly_price_non_negative", "monthly_price >= 0");
            table.HasCheckConstraint("ck_plans_per_order_price_non_negative", "per_order_price >= 0");
            table.HasCheckConstraint("ck_plans_trial_days_non_negative", "trial_days >= 0");
            table.HasCheckConstraint("ck_plans_name_not_blank", "btrim(name) <> ''");

            // The unique lower(name) index is an expression index: created in the Billing migration (SQL).
        });
    }
}
