using System.Globalization;
using System.Text.RegularExpressions;
using Oshpazim.Domain;

namespace Oshpazim.Infrastructure.Backups;

public enum BackupKind
{
    Nightly,
    PreDeploy,
}

/// <summary>A backup file in the backup directory and the moment it stands for.</summary>
public sealed record BackupFile(string Name, BackupKind Kind, DateTimeOffset TakenAt);

/// <summary>
/// File names: <c>oshpazim-nightly-2026-12-12.dump.age</c> (one per Tashkent date) and
/// <c>oshpazim-predeploy-20261212T183000Z-&lt;label&gt;.dump.age</c> (label: the commit being deployed).
/// </summary>
public static partial class BackupFiles
{
    public const string Suffix = ".dump.age";

    public const string PartialSuffix = ".tmp";

    public static string NightlyName(DateOnly tashkentDate) =>
        $"oshpazim-nightly-{tashkentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}{Suffix}";

    public static string PreDeployName(DateTimeOffset at, string label) =>
        IsLabel(label)
            ? $"oshpazim-predeploy-{at.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)}-{label}{Suffix}"
            : throw new ArgumentException("A label is 1-40 characters: a-z, 0-9 and '-'.", nameof(label));

    public static bool IsLabel(string label) => LabelPattern().IsMatch(label);

    /// <summary>The backup a file name stands for, or null for anything else (a partial file, a stranger).</summary>
    public static BackupFile? Parse(string name)
    {
        if (NightlyPattern().Match(name) is { Success: true } nightly
            && DateOnly.TryParseExact(nightly.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return new BackupFile(name, BackupKind.Nightly, TashkentTime.At(date, TimeOnly.MinValue));
        }

        if (PreDeployPattern().Match(name) is { Success: true } preDeploy
            && DateTime.TryParseExact(
                preDeploy.Groups[1].Value, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at))
        {
            return new BackupFile(name, BackupKind.PreDeploy, new DateTimeOffset(at, TimeSpan.Zero));
        }

        return null;
    }

    [GeneratedRegex("^[a-z0-9-]{1,40}$")]
    private static partial Regex LabelPattern();

    [GeneratedRegex(@"^oshpazim-nightly-(\d{4}-\d{2}-\d{2})\.dump\.age$")]
    private static partial Regex NightlyPattern();

    [GeneratedRegex(@"^oshpazim-predeploy-(\d{8}T\d{6}Z)-[a-z0-9-]{1,40}\.dump\.age$")]
    private static partial Regex PreDeployPattern();
}

/// <summary>Which backups to delete: older than the retention, never the newest one (whatever its age).</summary>
public static class BackupRetention
{
    public static IReadOnlyList<BackupFile> ToDelete(IEnumerable<BackupFile> files, DateTimeOffset now, int retentionDays)
    {
        var list = files.ToList();
        if (list.Count == 0)
        {
            return [];
        }

        var newest = list.MaxBy(file => file.TakenAt)!;
        var before = now.AddDays(-retentionDays);
        return list.Where(file => file != newest && file.TakenAt < before).OrderBy(file => file.TakenAt).ToList();
    }
}
