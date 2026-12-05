using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Cooks;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class BonusRuleConfiguration : IEntityTypeConfiguration<BonusRule>
{
    public void Configure(EntityTypeBuilder<BonusRule> builder)
    {
        builder.ToTable("bonus_rules", table =>
            table.HasCheckConstraint("ck_bonus_rules_threshold_positive", "threshold > 0"));
        builder.HasAlternateKey(rule => new { rule.Id, rule.CookId });
        builder.HasOne<Cook>().WithMany().HasForeignKey(rule => rule.CookId);
        builder.HasOne<Address>().WithMany()
            .HasForeignKey(rule => new { rule.AddressId, rule.CookId })
            .HasPrincipalKey(address => new { address.Id, address.CookId });
        builder.Property(rule => rule.Value).HasColumnType("jsonb");
    }
}
