using System.Diagnostics;

namespace Preppa.Domain.Tests;

/// <summary>
/// The platform was renamed from Oshpazim to Preppa (owner 2026-12-15). The former name must not come back in any tracked
/// file or path: bot texts, UI, code, deploy scripts and docs. Allowed: this guard, the landing test that checks the built
/// pages for it, and the rename note in <c>docs/HANDOFF.md</c>.
/// </summary>
public sealed class FormerBrandNameTests
{
    private const string FormerName = "oshpazim";

    private static readonly string[] Allowed =
    [
        "docs/HANDOFF.md",
        "web/landing/tests/landing.spec.ts",
        "tests/Domain.Tests/FormerBrandNameTests.cs",
    ];

    [Fact]
    public async Task NoTrackedFile_MentionsTheFormerName()
    {
        string[] args = ["grep", "--files-with-matches", "--ignore-case", "-I", "--fixed-strings", "-e", FormerName, "--", "."];
        var (exitCode, output) = await GitAsync([.. args, .. Allowed.Select(path => $":(exclude){path}")]);

        // git grep: 1 = nothing found, 0 = found
        Assert.True(exitCode is 0 or 1, $"git grep failed ({exitCode}): {output}");
        Assert.Equal([], Lines(output));
    }

    [Fact]
    public async Task NoTrackedPath_HasTheFormerName()
    {
        var (exitCode, output) = await GitAsync(["ls-files"]);

        Assert.Equal(0, exitCode);
        Assert.Equal([], Lines(output).Where(path => path.Contains(FormerName, StringComparison.OrdinalIgnoreCase)));
    }

    private static string[] Lines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static async Task<(int ExitCode, string Output)> GitAsync(IEnumerable<string> arguments)
    {
        var ct = TestContext.Current.CancellationToken;
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = RepositoryRoot(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info) ?? throw new InvalidOperationException("git did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = await process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return (process.ExitCode, await stdout + stderr);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Preppa.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
