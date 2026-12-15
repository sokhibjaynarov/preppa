using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Preppa.Domain.Platform;

namespace Preppa.Infrastructure.Persistence.Configurations;

internal sealed class AlertThrottleConfiguration : IEntityTypeConfiguration<AlertThrottle>
{
    public void Configure(EntityTypeBuilder<AlertThrottle> builder)
    {
        builder.ToTable("alert_throttles");
        builder.HasKey(throttle => throttle.Key);
    }
}
