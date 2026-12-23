using System.Diagnostics;

namespace Preppa.Domain.Tests;

/// <summary>The checkout the tests run from, for the guards that read its files or ask git which are tracked.</summary>
internal static class Repository
{
    public static string Root { get; } = FindRoot();

    /// <param name="relative">With forward slashes, as git writes it.</param>
    public static string PathTo(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    public static string Read(string relative) => File.ReadAllText(PathTo(relative));

    /// <summary>Runs git in the checkout; a guard decides for itself which exit codes are fine.</summary>
    public static async Task<(int ExitCode, string Output)> GitAsync(IEnumerable<string> arguments)
    {
        var ct = TestContext.Current.CancellationToken;
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = Root,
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

    public static string[] Lines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Preppa.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
