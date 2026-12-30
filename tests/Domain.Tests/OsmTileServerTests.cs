namespace Preppa.Domain.Tests;

/// <summary>
/// OSM's own tile servers are not for apps (tile usage policy); the code never points at them. Here and not beside the
/// API's map tests: it reads the web apps, and a pull request that changes only them runs no other tests of the backend.
/// </summary>
public sealed class OsmTileServerTests
{
    [Fact]
    public async Task NoSourceUsesTheOsmTileServer()
    {
        var (exitCode, output) = await Repository.GitAsync(
        [
            "grep", "--files-with-matches", "--ignore-case", "--untracked", "-I", "--fixed-strings", "-e", "tile.openstreetmap.org",
            "--", "src", "web/miniapp/src", "web/admin/src",
        ]);

        // git grep: 1 = nothing found, 0 = found
        Assert.True(exitCode is 0 or 1, $"git grep failed ({exitCode}): {output}");
        Assert.Equal([], Repository.Lines(output));
    }
}
