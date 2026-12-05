using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class AddressConfiguration : IEntityTypeConfiguration<Address>
{
    public void Configure(EntityTypeBuilder<Address> builder)
    {
        builder.ToTable("addresses", table =>
        {
            table.HasCheckConstraint("ck_addresses_delivery_fee_non_negative", "delivery_fee >= 0");

            // Shared: the cook's, no customer, its own fee. Personal: one customer's, no contact person and no own fee.
            table.HasCheckConstraint(
                "ck_addresses_kind_owner",
                "(kind = 'shared' AND cook_customer_id IS NULL AND delivery_fee IS NOT NULL) OR "
                + "(kind = 'personal' AND cook_customer_id IS NOT NULL AND delivery_fee IS NULL AND contact_name IS NULL AND contact_phone IS NULL)");
            table.HasCheckConstraint("ck_addresses_point_pair", "(lat IS NULL) = (lng IS NULL)");
            table.HasCheckConstraint("ck_addresses_point_range", "lat BETWEEN -90 AND 90 AND lng BETWEEN -180 AND 180");

            // A point is required, except on a personal address the cook entered for a phone customer (then the text is).
            table.HasCheckConstraint("ck_addresses_shared_point", "kind = 'personal' OR lat IS NOT NULL");
            table.HasCheckConstraint("ck_addresses_point_or_text", "lat IS NOT NULL OR btrim(coalesce(address_text, '')) <> ''");
        });
        builder.HasAlternateKey(address => new { address.Id, address.CookId });
        builder.HasOne<Cook>().WithMany().HasForeignKey(address => address.CookId);
        builder.HasOne<CookCustomer>().WithMany()
            .HasForeignKey(address => new { address.CookCustomerId, address.CookId })
            .HasPrincipalKey(customer => new { customer.Id, customer.CookId });
        builder.HasIndex(address => new { address.CookId, address.ClientRequestId })
            .IsUnique()
            .HasFilter("client_request_id IS NOT NULL");
    }
}
