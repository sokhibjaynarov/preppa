namespace Preppa.Domain.Tests;

/// <summary>
/// No tracked source file is longer than <see cref="MaxLines"/> lines. A longer one does several jobs, so a change of one
/// of them means reading all the others. It is split by responsibility, one class per job with a name that says which
/// (<c>OrderPlacement</c>, <c>OrderCancellation</c>), not into parts of one class. Not counted: the migrations, which EF
/// Core generates, and <c>DefaultTemplates</c>, a table of texts.
/// </summary>
public sealed class SourceFileSizeTests
{
    private const int MaxLines = 600;

    private static readonly string[] NotCounted =
    [
        "src/Infrastructure/Persistence/Migrations",
        "src/Domain/Platform/DefaultTemplates.cs",
    ];

    [Fact]
    public async Task NoSourceFile_IsLongerThanTheLimit()
    {
        string[] args = ["ls-files", "--", "src/*.cs"];
        var (exitCode, output) = await Repository.GitAsync([.. args, .. NotCounted.Select(path => $":(exclude){path}")]);
        Assert.True(exitCode == 0, $"git ls-files failed ({exitCode}): {output}");

        // A file that is deleted but not staged yet is still listed.
        var files = Repository.Lines(output).Where(path => File.Exists(Path.Combine(Repository.Root, path))).ToList();
        Assert.NotEmpty(files);

        var tooLong = files
            .Select(path => (Path: path, Lines: File.ReadLines(Path.Combine(Repository.Root, path)).Count()))
            .Where(file => file.Lines > MaxLines)
            .Select(file => $"{file.Path}: {file.Lines} lines")
            .ToList();
        Assert.True(
            tooLong.Count == 0,
            $"Longer than {MaxLines} lines. Split by responsibility, one class per job, not into parts of one class:\n{string.Join('\n', tooLong)}");
    }
}
