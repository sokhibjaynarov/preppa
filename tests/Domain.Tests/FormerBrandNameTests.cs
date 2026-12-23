namespace Preppa.Domain.Tests;

/// <summary>
/// The platform was renamed from Oshpazim to Preppa (owner 2026-12-15). The former name must not come back in any tracked
/// file or path: bot texts, UI, code, deploy scripts and docs. Allowed: this guard, the landing test that checks the built
/// pages for it, and the history of December 2026 in <c>docs/handoff</c>, which tells the rename.
/// </summary>
public sealed class FormerBrandNameTests
{
    private const string FormerName = "oshpazim";

    private static readonly string[] Allowed =
    [
        "docs/handoff/2026-12.md",
        "web/landing/tests/landing.spec.ts",
        "tests/Domain.Tests/FormerBrandNameTests.cs",
    ];

    [Fact]
    public async Task NoTrackedFile_MentionsTheFormerName()
    {
        string[] args = ["grep", "--files-with-matches", "--ignore-case", "-I", "--fixed-strings", "-e", FormerName, "--", "."];
        var (exitCode, output) = await Repository.GitAsync([.. args, .. Allowed.Select(path => $":(exclude){path}")]);

        // git grep: 1 = nothing found, 0 = found
        Assert.True(exitCode is 0 or 1, $"git grep failed ({exitCode}): {output}");
        Assert.Equal([], Repository.Lines(output));
    }

    [Fact]
    public async Task NoTrackedPath_HasTheFormerName()
    {
        var (exitCode, output) = await Repository.GitAsync(["ls-files"]);

        Assert.Equal(0, exitCode);
        Assert.Equal([], Repository.Lines(output).Where(path => path.Contains(FormerName, StringComparison.OrdinalIgnoreCase)));
    }
}
