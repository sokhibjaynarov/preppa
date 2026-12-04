using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Oshpazim.Infrastructure.Images;

namespace Oshpazim.Infrastructure.Tests.Images;

public sealed class ImageStorageOptionsTests
{
    private static readonly Dictionary<string, string?> FullR2 = new()
    {
        ["R2:AccountId"] = "0123456789abcdef0123456789abcdef",
        ["R2:AccessKeyId"] = "access-key-id",
        ["R2:SecretAccessKey"] = "secret-access-key",
        ["R2:Bucket"] = "oshpazim-dev",
        ["R2:PublicBaseUrl"] = "https://img.example.uz",
    };

    [Fact]
    public async Task NoR2Settings_ImagesAreUnavailable()
    {
        using var services = Build([]);

        var store = services.GetRequiredService<IImageStore>();
        var urls = services.GetRequiredService<ImageUrls>();

        await Assert.ThrowsAsync<ImageStoreUnavailableException>(
            () => store.PutAsync("k.webp", [1], ProcessedImage.ContentType, TestContext.Current.CancellationToken));
        Assert.Null(urls.For("cooks/1/dishes/a.webp"));
    }

    [Fact]
    public void AllR2Settings_UseR2Store()
    {
        using var services = Build(FullR2);

        Assert.IsType<R2ImageStore>(services.GetRequiredService<IImageStore>());
    }

    [Theory]
    [InlineData("R2:AccountId")]
    [InlineData("R2:AccessKeyId")]
    [InlineData("R2:SecretAccessKey")]
    [InlineData("R2:Bucket")]
    [InlineData("R2:PublicBaseUrl")]
    public void PartialR2Settings_FailValidation(string missing)
    {
        var settings = new Dictionary<string, string?>(FullR2) { [missing] = "" };
        using var services = Build(settings);

        var error = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<R2Options>>().Value);
        Assert.DoesNotContain("secret-access-key", error.Message);
    }

    [Theory]
    [InlineData("http://img.example.uz")]
    [InlineData("https://img.example.uz/?a=1")]
    [InlineData("https://img.example.uz/#x")]
    [InlineData("not a url")]
    public void PublicBaseUrl_MustBePlainHttps(string url)
    {
        var settings = new Dictionary<string, string?>(FullR2) { ["R2:PublicBaseUrl"] = url };
        using var services = Build(settings);

        Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<R2Options>>().Value);
    }

    [Theory]
    [InlineData("https://img.example.uz")]
    [InlineData("https://img.example.uz/")]
    public void ImageUrls_JoinPublicBaseUrlAndKey(string baseUrl)
    {
        var settings = new Dictionary<string, string?>(FullR2) { ["R2:PublicBaseUrl"] = baseUrl };
        using var services = Build(settings);

        var urls = services.GetRequiredService<ImageUrls>();

        Assert.Equal("https://img.example.uz/cooks/1/dishes/a.webp", urls.For("cooks/1/dishes/a.webp"));
        Assert.Null(urls.For(null));
    }

    private static ServiceProvider Build(Dictionary<string, string?> r2)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(r2)
            {
                ["ConnectionStrings:Postgres"] = "Host=localhost",
                ["Telegram:TokenEncryptionKey"] = Convert.ToBase64String(new byte[32]),
                ["Telegram:PlatformBotToken"] = "123456:AA-bb_cc",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddInfrastructure();
        return services.BuildServiceProvider();
    }
}
