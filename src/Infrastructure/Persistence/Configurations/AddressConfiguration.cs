using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Cooks;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class AddressConfiguration : IEntityTypeConfiguration<Address>
{
    public void Configure(EntityTypeBuilder<Address> builder)
    {
        builder.ToTable("addresses", table =>
        {
            // Shared: the cook's, no customer. Personal: one customer's, no contact person. The fee is the cook's terms (19-qadam).
            table.HasCheckConstraint(
                "ck_addresses_kind_owner",
                "(kind = 'shared' AND cook_customer_id IS NULL) OR "
                + "(kind = 'personal' AND cook_customer_id IS NOT NULL AND contact_name IS NULL AND contact_phone IS NULL)");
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
        // Named here, or EF takes it away: the unique index starts with cook_id too, but holds only a part of the rows.
        builder.HasIndex(address => address.CookId);
        builder.HasIndex(address => new { address.CookId, address.ClientRequestId })
            .IsUnique()
            .HasFilter("client_request_id IS NOT NULL");
    }
}
