using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Delivery;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class DeliveryTermsConfiguration : IEntityTypeConfiguration<DeliveryTerms>
{
    public void Configure(EntityTypeBuilder<DeliveryTerms> builder)
    {
        builder.ToTable("delivery_terms", table =>
        {
            table.HasCheckConstraint("ck_delivery_terms_fees", "fixed_fee BETWEEN 0 AND 1000000 AND base_fee BETWEEN 0 AND 1000000 AND per_km_fee BETWEEN 0 AND 100000");
            table.HasCheckConstraint("ck_delivery_terms_km", "(max_radius_km IS NULL OR max_radius_km BETWEEN 0.5 AND 100) AND (free_within_km IS NULL OR free_within_km BETWEEN 0.5 AND 100)");
            table.HasCheckConstraint("ck_delivery_terms_free_from", "(free_from_subtotal IS NULL OR free_from_subtotal >= 1) AND (free_from_portions IS NULL OR free_from_portions BETWEEN 1 AND 1000)");
            table.HasCheckConstraint("ck_delivery_terms_kitchen_pair", "(kitchen_lat IS NULL) = (kitchen_lng IS NULL)");
            table.HasCheckConstraint("ck_delivery_terms_kitchen_range", "kitchen_lat BETWEEN -90 AND 90 AND kitchen_lng BETWEEN -180 AND 180");
            table.HasCheckConstraint("ck_delivery_terms_pickup_pair", "(pickup_lat IS NULL) = (pickup_lng IS NULL)");
            table.HasCheckConstraint("ck_delivery_terms_pickup_range", "pickup_lat BETWEEN -90 AND 90 AND pickup_lng BETWEEN -180 AND 180");

            // The distance needs the kitchen point; a pickup offer needs its place.
            table.HasCheckConstraint("ck_delivery_terms_kitchen_required", "(mode <> 'distance' AND free_within_km IS NULL) OR kitchen_lat IS NOT NULL");
            table.HasCheckConstraint("ck_delivery_terms_pickup_text", "NOT pickup_enabled OR btrim(coalesce(pickup_text, '')) <> ''");
        });
        builder.Property(terms => terms.MaxRadiusKm).HasPrecision(4, 1);
        builder.Property(terms => terms.FreeWithinKm).HasPrecision(4, 1);
        builder.Property(terms => terms.PickupText).HasMaxLength(DeliveryRules.MaxTextLength);
        builder.Property(terms => terms.PickupLandmark).HasMaxLength(DeliveryRules.MaxTextLength);
        builder.Property(terms => terms.PickupNote).HasMaxLength(DeliveryRules.MaxTextLength);
        builder.HasOne<Cook>().WithOne().HasForeignKey<DeliveryTerms>(terms => terms.CookId);
        builder.HasIndex(terms => terms.CookId).IsUnique();
    }
}
