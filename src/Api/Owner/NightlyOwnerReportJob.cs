using System.Globalization;
using System.Text.Json;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Admin;
using Oshpazim.Api.Deadlines;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.Outbox;
using Oshpazim.Domain;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Telegram.Bots;

namespace Oshpazim.Api.Owner;

/// <summary>
/// NightlyOwnerReport (SPEC "Background job'lar": daily 21:00, "sozlanadi"): runs every minute and, once Tashkent time
/// reaches <c>settings.nightly_report_time</c> (a JSON string <c>"HH:mm"</c>, default 21:00), sends the report to every
/// owner through the platform bot. Once per date: the first message of each owner's report carries
/// <c>alert_key = nightly:&lt;date&gt;</c>, unique per chat, so a second run (or a restart) sends nothing. A server that
/// was down at 21:00 sends the report when it comes back the same evening.
/// </summary>
public sealed class NightlyOwnerReportJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<NightlyOwnerReportJob> logger)
{
    public const string Id = "nightly-owner-report";
    public const string SettingKey = "nightly_report_time";
    public static readonly TimeOnly DefaultTime = new(21, 0);

    [AutomaticRetry(Attempts = 0)] // the next minute's run is the retry
    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public Task RunAsync(CancellationToken cancellationToken) => RunOnceAsync(time.GetUtcNow(), null, null, cancellationToken);

    /// <param name="onlyCookIds">
    /// Only these cooks, under a key of their own (tests share one database and one date); null: every cook.
    /// </param>
    /// <param name="onlyOwnerTelegramIds">Only these owners (tests: their own owner); null: every owner.</param>
    /// <returns>True when the report was queued now.</returns>
    public async Task<bool> RunOnceAsync(
        DateTimeOffset now,
        IReadOnlyCollection<long>? onlyCookIds,
        IReadOnlyCollection<long>? onlyOwnerTelegramIds,
        CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<OshpazimDbContext>();

        var today = TashkentTime.Today(now);
        if (TashkentTime.TimeOfDay(now) < await ReportTimeAsync(db, cancellationToken))
        {
            return false;
        }

        var key = "nightly:" + today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            + (onlyCookIds is null ? "" : ":" + string.Join(',', onlyCookIds.Order()));
        if (await db.OutboxMessages.AnyAsync(message => message.AlertKey == key, cancellationToken))
        {
            return false;
        }

        var ownerBot = services.GetRequiredService<OwnerBot>();
        var owners = (await ownerBot.OwnersAsync(cancellationToken))
            .Where(owner => onlyOwnerTelegramIds is null || onlyOwnerTelegramIds.Contains(owner.TelegramUserId))
            .ToList();
        if (owners.Count == 0)
        {
            return false;
        }

        // The view is refreshed every 5 minutes; the report reads it as of now.
        await services.GetRequiredService<PlatformStats>().RefreshAsync(cancellationToken);

        var outbox = services.GetRequiredService<BotOutbox>();
        var platform = services.GetRequiredService<PlatformBot>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        foreach (var owner in owners)
        {
            var parts = DeadlineSummary.Split(await ownerBot.NightlyReportAsync(owner.Language, now, onlyCookIds, cancellationToken));
            for (var i = 0; i < parts.Count; i++)
            {
                outbox.Send(platform.Id, owner.TelegramUserId, parts[i], alertKey: i == 0 ? key : null);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        services.GetRequiredService<AfterCommit>().Run();
        logger.LogInformation("Nightly owner report for {Date} queued for {Owners} owners.", today, owners.Count);
        return true;
    }

    /// <summary>The report time from <c>settings</c>, or 21:00 when unset or unreadable.</summary>
    public static async Task<TimeOnly> ReportTimeAsync(OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var value = await db.Settings.AsNoTracking()
            .Where(setting => setting.Key == SettingKey).Select(setting => setting.Value).SingleOrDefaultAsync(cancellationToken);
        try
        {
            return value is not null
                && JsonSerializer.Deserialize<string>(value) is { } text
                && TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                ? at
                : DefaultTime;
        }
        catch (JsonException)
        {
            return DefaultTime;
        }
    }
}
