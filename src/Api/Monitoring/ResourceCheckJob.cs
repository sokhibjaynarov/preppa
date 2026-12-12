using System.Globalization;
using Hangfire;
using Microsoft.Extensions.Options;
using Oshpazim.Api.Owner;
using Oshpazim.Infrastructure.Backups;

namespace Oshpazim.Api.Monitoring;

/// <summary>Section <c>Monitoring:Resources</c>. Off by default: only the production compose file turns it on.</summary>
public sealed class ResourceCheckOptions
{
    public const string SectionName = "Monitoring:Resources";

    public bool Enabled { get; set; }

    public int MemoryPercent { get; set; } = 80;

    public int DiskPercent { get; set; } = 80;

    /// <summary>The host's memory (a container's <c>/proc/meminfo</c> is the host's).</summary>
    public string MemInfoPath { get; set; } = "/proc/meminfo";

    /// <summary>A path on the host's disk (production: the backup directory, a bind mount of the host's root file system).</summary>
    public string DiskPath { get; set; } = "/";

    /// <summary>A newest backup older than this means NightlyBackup did not run.</summary>
    public int BackupMaxAgeHours { get; set; } = 26;
}

/// <summary>The server's memory and disk use, in whole percent (null when unknown).</summary>
public interface IServerResources
{
    int? MemoryPercent();

    int? DiskPercent();
}

public sealed class HostResources(IOptions<ResourceCheckOptions> options) : IServerResources
{
    public int? MemoryPercent()
    {
        try
        {
            return MemInfo.UsedPercent(File.ReadAllText(options.Value.MemInfoPath));
        }
        catch (IOException)
        {
            return null;
        }
    }

    public int? DiskPercent()
    {
        var drive = new DriveInfo(options.Value.DiskPath);
        return drive.TotalSize == 0 ? null : (int)((drive.TotalSize - drive.AvailableFreeSpace) * 100 / drive.TotalSize);
    }
}

public static class MemInfo
{
    /// <summary><c>100 − MemAvailable / MemTotal</c> from <c>/proc/meminfo</c>, or null without both lines.</summary>
    public static int? UsedPercent(string memInfo)
    {
        long? total = null, available = null;
        foreach (var line in memInfo.Split('\n'))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var kilobytes))
            {
                switch (parts[0])
                {
                    case "MemTotal:": total = kilobytes; break;
                    case "MemAvailable:": available = kilobytes; break;
                }
            }
        }

        return total is > 0 && available is { } free ? (int)(100 - free * 100 / total.Value) : null;
    }
}

/// <summary>
/// ResourceCheck (SPEC "Background job'lar", Production deploy), every 5 minutes when <c>Monitoring:Resources:Enabled</c>:
/// the server's RAM or disk above its limit (80%) alerts the owners (<c>owner.memory_high</c>, <c>owner.disk_high</c>), and
/// so does a newest backup older than 26 hours (<c>owner.backup_stale</c>: NightlyBackup did not run, e.g. the API was
/// down at 03:30). Each at most every 6 hours (<c>alert_throttles</c>, 7-qadam dedupe).
/// </summary>
public sealed class ResourceCheckJob(
    IServiceScopeFactory scopes, IServerResources resources, IOptions<ResourceCheckOptions> options, TimeProvider time)
{
    public const string Id = "resource-check";

    public const string Cron = "*/5 * * * *";

    public static readonly TimeSpan AlertInterval = TimeSpan.FromHours(6);

    /// <summary>With no backup at all, the clock starts when this process first ran the check.</summary>
    private readonly DateTimeOffset _since = time.GetUtcNow();

    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public Task RunAsync(CancellationToken cancellationToken) =>
        options.Value.Enabled ? RunOnceAsync(null, cancellationToken) : Task.FromResult<IReadOnlyList<string>>([]);

    /// <returns>The throttle keys alerted about now.</returns>
    public async Task<IReadOnlyList<string>> RunOnceAsync(IReadOnlyCollection<long>? onlyOwnerTelegramIds, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var alerted = new List<string>();
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;

        async Task AlertAsync(string throttleKey, string template, params (string, string)[] values)
        {
            if (await ThrottledOwnerAlert.SendAsync(services, throttleKey, AlertInterval, template, onlyOwnerTelegramIds, cancellationToken, values))
            {
                alerted.Add(throttleKey);
            }
        }

        if (resources.MemoryPercent() is { } memory && memory > settings.MemoryPercent)
        {
            await AlertAsync("resources:ram", "owner.memory_high", ("percent", Format(memory)), ("limit", Format(settings.MemoryPercent)));
        }

        if (resources.DiskPercent() is { } disk && disk > settings.DiskPercent)
        {
            await AlertAsync("resources:disk", "owner.disk_high", ("percent", Format(disk)), ("limit", Format(settings.DiskPercent)));
        }

        var backups = services.GetRequiredService<DatabaseBackups>();
        if (backups.IsConfigured)
        {
            var now = time.GetUtcNow();
            var newest = backups.NewestWrittenAt() ?? _since;
            if (now - newest > TimeSpan.FromHours(settings.BackupMaxAgeHours))
            {
                await AlertAsync("backup:stale", "owner.backup_stale", ("hours", Format((int)(now - newest).TotalHours)));
            }
        }

        return alerted;
    }

    private static string Format(int value) => value.ToString(CultureInfo.InvariantCulture);
}
