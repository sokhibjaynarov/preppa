using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;

namespace Oshpazim.Api.Tests.Maps;

/// <summary>
/// SPEC "Joylashuv va xarita": the map style comes from <c>Maps:StyleUrl</c> (no hard-coded tile server); the
/// Mini App and, in step 13, the courier page read it anonymously (plan decision 8).
/// </summary>
public sealed class MapsConfigTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Anonymous_GetsTheDefaultStyle_Cacheable()
    {
        await using var factory = new ApiFactory(UnreachablePostgres.ConnectionString());
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/maps/config", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(Ct);
        Assert.Equal("https://tiles.openfreemap.org/styles/liberty", body!["styleUrl"]);
        Assert.Equal("public, max-age=300", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task TheSetting_ChangesTheStyle()
    {
        await using var factory = new ApiFactory(
            UnreachablePostgres.ConnectionString(),
            new Dictionary<string, string?> { ["Maps:StyleUrl"] = "https://maps.oshpazim.test/style.json" });
        using var client = factory.CreateClient();

        var body = await client.GetFromJsonAsync<Dictionary<string, string>>("/api/maps/config", Ct);

        Assert.Equal("https://maps.oshpazim.test/style.json", body!["styleUrl"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://tiles.example.com/style.json")]
    [InlineData("not a url")]
    public async Task Startup_Fails_WithoutAnHttpsStyleUrl(string styleUrl)
    {
        await using var factory = new ApiFactory(
            UnreachablePostgres.ConnectionString(),
            new Dictionary<string, string?> { ["Maps:StyleUrl"] = styleUrl });

        var exception = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Contains("Maps:StyleUrl must be an https URL.", exception.Failures);
    }

    /// <summary>OSM's own tile servers are not for apps (tile usage policy); the code never points at them.</summary>
    [Fact]
    public void NoSourceUsesTheOsmTileServer()
    {
        var root = RepositoryRoot();
        var offenders = new[] { Path.Combine(root, "src"), Path.Combine(root, "web", "miniapp", "src"), Path.Combine(root, "web", "admin", "src") }
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(file).Contains("tile.openstreetmap.org", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.Empty(offenders);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Oshpazim.slnx")) && !Directory.Exists(Path.Combine(directory.FullName, ".git")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
