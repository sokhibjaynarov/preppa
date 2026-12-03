using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class BonusApplicationConfiguration : IEntityTypeConfiguration<BonusApplication>
{
    public void Configure(EntityTypeBuilder<BonusApplication> builder)
    {
        builder.ToTable("bonus_applications", table =>
            table.HasCheckConstraint("ck_bonus_applications_amount_non_negative", "amount >= 0"));
        builder.HasOne<BonusRule>().WithMany()
            .HasForeignKey(application => new { application.RuleId, application.CookId })
            .HasPrincipalKey(rule => new { rule.Id, rule.CookId });
        builder.HasOne<DailyMenu>().WithMany()
            .HasForeignKey(application => new { application.MenuId, application.CookId })
            .HasPrincipalKey(menu => new { menu.Id, menu.CookId });
        builder.HasOne<Office>().WithMany()
            .HasForeignKey(application => new { application.OfficeId, application.CookId })
            .HasPrincipalKey(office => new { office.Id, office.CookId });
        builder.HasOne<Order>().WithMany()
            .HasForeignKey(application => new { application.OrderId, application.CookId })
            .HasPrincipalKey(order => new { order.Id, order.CookId });
    }
}
