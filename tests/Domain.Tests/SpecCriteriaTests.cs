using System.Text.Json;
using System.Text.RegularExpressions;

namespace Preppa.Domain.Tests;

/// <summary>
/// "Qabul mezonlari" of <c>docs/SPEC.md</c> and <c>docs/acceptance-criteria.json</c>, which names the tests of each of
/// them. A criterion is ticked when tests alone prove it; one that a person must look at as well stays open and says what
/// to do (<c>— qo'lda: …</c>). A new criterion is written open and without an entry; its tests bring the entry and the tick.
/// </summary>
public sealed partial class SpecCriteriaTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly IReadOnlyList<Criterion> Criteria = ReadCriteria();

    private static readonly IReadOnlyList<Entry> Entries =
        JsonSerializer.Deserialize<List<Entry>>(Repository.Read("docs/acceptance-criteria.json"), Json)!;

    /// <param name="Beginning">The first words of the criterion, enough to tell it from the others.</param>
    /// <param name="Tests">
    /// <c>Class.Method</c>, <c>web/…/file.test.ts: title</c> or a script that a workflow runs.
    /// </param>
    private sealed record Entry(string Beginning, IReadOnlyList<string> Tests);

    private sealed record Criterion(bool IsTicked, string Text);

    [Fact]
    public void ATickedCriterion_HasATest_AndNothingLeftForAPerson()
    {
        var unproven = Criteria
            .Where(criterion => criterion.IsTicked)
            .Where(criterion => criterion.Text.Contains("— qo'lda:", StringComparison.Ordinal) || TestsOf(criterion).Count == 0)
            .Select(criterion => criterion.Text);

        Assert.Equal([], unproven);
    }

    [Fact]
    public void AnOpenCriterionWithTests_SaysWhatAPersonHasToLookAt()
    {
        var forgotten = Criteria
            .Where(criterion => !criterion.IsTicked && TestsOf(criterion).Count > 0)
            .Where(criterion => !criterion.Text.Contains("— qo'lda: ", StringComparison.Ordinal))
            .Select(criterion => criterion.Text);

        Assert.Equal([], forgotten);
    }

    [Fact]
    public void EveryEntry_BelongsToOneCriterion()
    {
        var lost = Entries
            .Select(entry => (entry.Beginning, Count: Criteria.Count(criterion => Begins(criterion, entry))))
            .Where(found => found.Count != 1)
            .Select(found => $"{found.Count} criteria begin with: {found.Beginning}");

        Assert.Equal([], lost);
    }

    [Fact]
    public void EveryNamedTest_Exists()
    {
        var backend = Directory.EnumerateFiles(Repository.PathTo("tests"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !BuildOutput().IsMatch(path))
            .Select(File.ReadAllText)
            .ToList();
        var workflows = Directory.EnumerateFiles(Repository.PathTo(".github/workflows")).Select(File.ReadAllText).ToList();
        var web = new Dictionary<string, string>();

        var missing = Entries.SelectMany(entry => entry.Tests).Distinct().Where(test => !Exists(test));

        Assert.Equal([], missing);

        bool Exists(string test)
        {
            if (test.EndsWith(".sh", StringComparison.Ordinal))
            {
                return File.Exists(Repository.PathTo(test)) && workflows.Any(workflow => workflow.Contains(test, StringComparison.Ordinal));
            }

            if (test.StartsWith("web/", StringComparison.Ordinal))
            {
                var (file, title) = Split(test, ": ");
                if (!web.TryGetValue(file, out var text))
                {
                    text = File.Exists(Repository.PathTo(file)) ? EscapedQuote().Replace(Repository.Read(file), "$1") : "";
                    web.Add(file, text);
                }

                return text.Contains(title, StringComparison.Ordinal);
            }

            var (type, method) = Split(test, ".");
            return backend.Any(text => Regex.IsMatch(text, $@"\bclass {type}\b") && Regex.IsMatch(text, $@"\b{method}\("));
        }
    }

    private static IReadOnlyList<string> TestsOf(Criterion criterion) =>
        Entries.SingleOrDefault(entry => Begins(criterion, entry))?.Tests ?? [];

    private static bool Begins(Criterion criterion, Entry entry) => criterion.Text.StartsWith(entry.Beginning, StringComparison.Ordinal);

    private static (string Before, string After) Split(string text, string separator)
    {
        var at = text.IndexOf(separator, StringComparison.Ordinal);
        Assert.True(at > 0, $"Not a test's name: {text}");
        return (text[..at], text[(at + separator.Length)..]);
    }

    private static List<Criterion> ReadCriteria()
    {
        var section = Repository.Read("docs/SPEC.md").ReplaceLineEndings("\n").Split('\n')
            .SkipWhile(line => !line.StartsWith("## Qabul mezonlari", StringComparison.Ordinal))
            .Skip(1)
            .TakeWhile(line => !line.StartsWith("## ", StringComparison.Ordinal));
        var criteria = section
            .Select(line => CheckBox().Match(line))
            .Where(match => match.Success)
            .Select(match => new Criterion(match.Groups[1].Value == "x", match.Groups[2].Value))
            .ToList();
        Assert.NotEmpty(criteria);
        return criteria;
    }

    [GeneratedRegex(@"^- \[( |x)\] (.+)$")]
    private static partial Regex CheckBox();

    [GeneratedRegex(@"[\\/](bin|obj)[\\/]")]
    private static partial Regex BuildOutput();

    [GeneratedRegex(@"\\(['""`])")]
    private static partial Regex EscapedQuote();
}
