using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class LocationRequestConfiguration : IEntityTypeConfiguration<LocationRequest>
{
    public void Configure(EntityTypeBuilder<LocationRequest> builder)
    {
        builder.ToTable("location_requests", table =>
        {
            table.HasCheckConstraint("ck_location_requests_point_pair", "(lat IS NULL) = (lng IS NULL)");
            table.HasCheckConstraint("ck_location_requests_point_range", "lat BETWEEN -90 AND 90 AND lng BETWEEN -180 AND 180");
        });
        builder.HasOne<User>().WithMany().HasForeignKey(request => request.UserId);

        // One request per user and bot: asking again resets it (INSERT ... ON CONFLICT).
        builder.HasIndex(request => new { request.UserId, request.BotId }).IsUnique();
    }
}
