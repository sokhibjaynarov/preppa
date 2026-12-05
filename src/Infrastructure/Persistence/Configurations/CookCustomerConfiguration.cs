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

        // DEFAULT true turns it on for existing rows and raw inserts; EF always writes the entity's own value (a bool
        // default would otherwise make a false look "unset").
        builder.Property(customer => customer.DebtRemindersEnabled).HasDefaultValue(true).ValueGeneratedNever();
        builder.HasOne<Cook>().WithMany().HasForeignKey(customer => customer.CookId);
        builder.HasOne(customer => customer.User).WithMany(user => user.CustomerProfiles)
            .HasForeignKey(customer => customer.UserId);
        builder.HasOne<Address>().WithMany()
            .HasForeignKey(customer => new { customer.DefaultAddressId, customer.CookId })
            .HasPrincipalKey(address => new { address.Id, address.CookId });
        builder.HasIndex(customer => new { customer.CookId, customer.UserId }).IsUnique();
    }
}
