using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Receipts;

namespace Oshpazim.Infrastructure.Tests.Receipts;

public sealed class ReceiptOptionsTests
{
    private static readonly string Key = ReceiptCipherTests.NewKey();

    private static readonly Dictionary<string, string?> R2 = new()
    {
        ["R2:AccountId"] = "0123456789abcdef0123456789abcdef",
        ["R2:AccessKeyId"] = "access-key-id",
        ["R2:SecretAccessKey"] = "secret-access-key",
        ["R2:Bucket"] = "oshpazim-dev",
        ["R2:PublicBaseUrl"] = "https://img.example.uz",
    };

    private static Dictionary<string, string?> Full(params (string Key, string? Value)[] changes)
    {
        var settings = new Dictionary<string, string?>(R2)
        {
            ["Receipts:Bucket"] = "oshpazim-receipts-dev",
            ["Receipts:EncryptionKey"] = Key,
        };
        foreach (var (key, value) in changes)
        {
            settings[key] = value;
        }

        return settings;
    }

    [Fact]
    public async Task NoReceiptSettings_ReceiptsAreUnavailable()
    {
        using var services = Build(R2);

        var store = services.GetRequiredService<IReceiptStore>();
        Assert.False(store.IsConfigured);
        await Assert.ThrowsAsync<ImageStoreUnavailableException>(() => store.PutAsync("1/a", [1], TestContext.Current.CancellationToken));
    }

    [Fact]
    public void AllSettings_UseThePrivateR2Bucket()
    {
        using var services = Build(Full());

        var store = Assert.IsType<R2ReceiptStore>(services.GetRequiredService<IReceiptStore>());
        Assert.True(store.IsConfigured);
        Assert.Equal("1", services.GetRequiredService<ReceiptCipher>().CurrentKeyId);
    }

    [Theory]
    [InlineData("Receipts:Bucket", "")]
    [InlineData("Receipts:EncryptionKey", "")]
    [InlineData("Receipts:EncryptionKey", "c2hvcnQ=")] // 5 bytes
    [InlineData("Receipts:Bucket", "oshpazim-dev")] // the public photos bucket
    [InlineData("Receipts:EncryptionKeyId", "has space")]
    [InlineData("Receipts:PreviousEncryptionKeys", "old")]
    [InlineData("Receipts:PreviousEncryptionKeys", "1:c2hvcnQ=")]
    [InlineData("R2:AccountId", "")] // receipts without R2 credentials (R2 then also fails its own check)
    public void BrokenSettings_FailValidation_WithoutPrintingTheKey(string key, string value)
    {
        using var services = Build(Full((key, value)));

        var error = Assert.Throws<OptionsValidationException>(() =>
        {
            _ = services.GetRequiredService<IOptions<R2Options>>().Value;
            _ = services.GetRequiredService<IOptions<ReceiptOptions>>().Value;
        });
        Assert.DoesNotContain(Key, error.Message);
        Assert.DoesNotContain("secret-access-key", error.Message);
    }

    [Fact]
    public void PreviousKeyWithTheCurrentId_FailsValidation()
    {
        using var services = Build(Full(("Receipts:PreviousEncryptionKeys", $"1:{ReceiptCipherTests.NewKey()}")));

        Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<ReceiptOptions>>().Value);
    }

    private static ServiceProvider Build(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddReceipts();
        services.AddOptions<R2Options>().BindConfiguration(R2Options.SectionName)
            .Validate(options => !options.IsConfigured || options.IsComplete, "R2 incomplete.");
        return services.BuildServiceProvider();
    }
}
