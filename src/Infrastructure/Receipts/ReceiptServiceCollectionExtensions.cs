using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Oshpazim.Infrastructure.Images;

namespace Oshpazim.Infrastructure.Receipts;

public static class ReceiptServiceCollectionExtensions
{
    /// <summary>Receipt options (validated at start), the cipher, the private store and <see cref="ReceiptFiles"/>.</summary>
    public static IServiceCollection AddReceipts(this IServiceCollection services)
    {
        services.AddOptions<ReceiptOptions>()
            .BindConfiguration(ReceiptOptions.SectionName)
            .Validate(options => !options.IsConfigured || !string.IsNullOrWhiteSpace(options.Bucket), "Receipts:Bucket (R2_RECEIPTS_BUCKET) must be set.")
            .Validate(options => !options.IsConfigured || options.TryReadKeys(out _) is not null, "Receipts: an encryption key or key id is malformed (expected base64 of 32 bytes; ids of 1-32 letters, digits, '.', '_' or '-').")
            .Validate<IOptions<R2Options>>(
                (options, r2) => !options.IsConfigured || r2.Value.IsConfigured,
                "Receipts need R2 (R2_ACCOUNT_ID, R2_ACCESS_KEY_ID, R2_SECRET_ACCESS_KEY) to be configured.")
            .Validate<IOptions<R2Options>>(
                (options, r2) => !options.IsConfigured || !string.Equals(options.Bucket.Trim(), r2.Value.Bucket.Trim(), StringComparison.OrdinalIgnoreCase),
                "Receipts:Bucket must be a private bucket of its own, not the public photos bucket (R2_BUCKET).")
            .ValidateOnStart();

        services.TryAddSingleton<IReceiptStore>(provider =>
        {
            var receipts = provider.GetRequiredService<IOptions<ReceiptOptions>>();
            return receipts.Value.IsConfigured
                ? new R2ReceiptStore(provider.GetRequiredService<IOptions<R2Options>>(), receipts, provider.GetService<ILogger<R2ImageStore>>())
                : new UnconfiguredReceiptStore();
        });
        services.TryAddSingleton(provider =>
        {
            var receipts = provider.GetRequiredService<IOptions<ReceiptOptions>>();
            return new ReceiptFiles(
                provider.GetRequiredService<IReceiptStore>(),
                receipts.Value.IsConfigured ? provider.GetRequiredService<ReceiptCipher>() : null,
                provider.GetRequiredService<ImageGate>());
        });
        // Resolved only when receipts are configured (it refuses to start without a valid key).
        services.TryAddSingleton(provider => new ReceiptCipher(provider.GetRequiredService<IOptions<ReceiptOptions>>()));
        return services;
    }
}
