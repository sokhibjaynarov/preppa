using Microsoft.Extensions.Options;
using Oshpazim.Infrastructure.Images;
using static Oshpazim.Infrastructure.Tests.Images.TestImages;

namespace Oshpazim.Infrastructure.Tests.Images;

/// <summary>
/// Talks to the real dev bucket (<c>oshpazim-dev</c>). Keys come from the environment (<c>R2__AccountId</c>, …)
/// or from <c>deploy/.env</c> (<c>R2_ACCOUNT_ID</c>, …); without them (CI) the test is skipped.
/// </summary>
public sealed class R2ImageStoreTests
{
    private static readonly (string Option, string EnvFileKey)[] Settings =
    [
        ("AccountId", "R2_ACCOUNT_ID"),
        ("AccessKeyId", "R2_ACCESS_KEY_ID"),
        ("SecretAccessKey", "R2_SECRET_ACCESS_KEY"),
        ("Bucket", "R2_BUCKET"),
        ("PublicBaseUrl", "R2_PUBLIC_BASE_URL"),
    ];

    [Fact]
    public async Task Put_IsServedFromPublicDomain_ThenDeleted()
    {
        var options = LoadOptions();
        Assert.SkipWhen(options is null, "R2 dev bucket keys are not set (R2__* environment or deploy/.env).");
        var ct = TestContext.Current.CancellationToken;
        using var store = new R2ImageStore(Options.Create(options));
        var image = ImageProcessor.ToWebp(Jpeg(1200, 900));
        var key = $"tests/{Guid.CreateVersion7():N}.webp";

        try
        {
            await store.PutAsync(key, image.Content, ProcessedImage.ContentType, ct);

            Assert.Equal(image.Content, await store.GetAsync(key, ct));

            // The Mini App reads images straight from the bucket's public domain.
            using var http = new HttpClient();
            using var response = await http.GetAsync(new ImageUrls(Options.Create(options)).For(key), ct);
            Assert.True(response.IsSuccessStatusCode, $"Public URL returned {(int)response.StatusCode}.");
            Assert.Equal("image/webp", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(image.Content, await response.Content.ReadAsByteArrayAsync(ct));
        }
        finally
        {
            await store.DeleteAsync(key, CancellationToken.None);
        }

        Assert.Null(await store.GetAsync(key, ct));
    }

    private static R2Options? LoadOptions()
    {
        var envFile = ReadEnvFile();
        var values = Settings.ToDictionary(
            setting => setting.Option,
            setting => Environment.GetEnvironmentVariable($"R2__{setting.Option}") is { Length: > 0 } fromEnvironment
                ? fromEnvironment
                : envFile.GetValueOrDefault(setting.EnvFileKey, ""));

        if (values.Values.Any(string.IsNullOrWhiteSpace))
        {
            return null;
        }

        return new R2Options
        {
            AccountId = values["AccountId"],
            AccessKeyId = values["AccessKeyId"],
            SecretAccessKey = values["SecretAccessKey"],
            Bucket = values["Bucket"],
            PublicBaseUrl = values["PublicBaseUrl"],
        };
    }

    private static Dictionary<string, string> ReadEnvFile()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Oshpazim.slnx")))
        {
            directory = directory.Parent;
        }

        var path = directory is null ? null : Path.Combine(directory.FullName, "deploy", ".env");
        if (path is null || !File.Exists(path))
        {
            return [];
        }

        return File.ReadLines(path)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#') && line.Contains('='))
            .Select(line => line.Split('=', 2))
            .GroupBy(parts => parts[0].Trim())
            .ToDictionary(group => group.Key, group => group.Last()[1].Trim().Trim('"'));
    }
}
