using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class CookCustomerConfiguration : IEntityTypeConfiguration<CookCustomer>
{
    public void Configure(EntityTypeBuilder<CookCustomer> builder)
    {
        builder.ToTable("cook_customers");
        builder.HasAlternateKey(customer => new { customer.Id, customer.CookId });

        builder.HasOne<Cook>().WithMany().HasForeignKey(customer => customer.CookId);
        builder.HasOne(customer => customer.User).WithMany(user => user.CustomerProfiles)
            .HasForeignKey(customer => customer.UserId);
        builder.HasOne<Address>().WithMany()
            .HasForeignKey(customer => new { customer.DefaultAddressId, customer.CookId })
            .HasPrincipalKey(address => new { address.Id, address.CookId });
        builder.HasIndex(customer => new { customer.CookId, customer.UserId }).IsUnique();
    }
}
