using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class CookCustomerConfiguration : IEntityTypeConfiguration<CookCustomer>
{
    public void Configure(EntityTypeBuilder<CookCustomer> builder)
    {
        builder.ToTable("cook_customers", table =>
            table.HasCheckConstraint("ck_cook_customers_credit_limit_non_negative", "credit_limit >= 0"));
        builder.HasAlternateKey(customer => new { customer.Id, customer.CookId });
        builder.HasOne<Cook>().WithMany().HasForeignKey(customer => customer.CookId);
        builder.HasOne(customer => customer.User).WithMany(user => user.CustomerProfiles)
            .HasForeignKey(customer => customer.UserId);
        builder.HasOne<Office>().WithMany()
            .HasForeignKey(customer => new { customer.OfficeId, customer.CookId })
            .HasPrincipalKey(office => new { office.Id, office.CookId });
        builder.HasIndex(customer => new { customer.CookId, customer.UserId }).IsUnique();
    }
}
