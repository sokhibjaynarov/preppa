using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Platform;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class AlertThrottleConfiguration : IEntityTypeConfiguration<AlertThrottle>
{
    public void Configure(EntityTypeBuilder<AlertThrottle> builder)
    {
        builder.ToTable("alert_throttles");
        builder.HasKey(throttle => throttle.Key);
    }
}
