using System.Globalization;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram.Bots;
using Telegram.Bot;

namespace Oshpazim.Api.Owner;

/// <summary>
/// WebhookHealthCheck (SPEC "Background job'lar"; "Darhol yuboriladigan ogohlantirishlar": "Webhook'da 50+ kutayotgan
/// update yoki 5 daqiqada xato"), every 5 minutes: <c>getWebhookInfo</c> of the platform bot and every active cook
/// bot. 50 or more pending updates, or a delivery error in the last 5 minutes, alerts the owners — per bot at most
/// once per 30 minutes (<c>alert_throttles</c>, <c>webhook:&lt;botId&gt;</c>). A bot whose call fails is skipped:
/// the failure is already in <c>bot_errors</c>.
/// </summary>
public sealed class WebhookHealthCheckJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<WebhookHealthCheckJob> logger)
{
    public const string Id = "webhook-health-check";
    public const int PendingAlert = 50;
    public static readonly TimeSpan RecentError = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan AlertInterval = TimeSpan.FromMinutes(30);

    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public Task RunAsync(CancellationToken cancellationToken) => RunOnceAsync(null, null, cancellationToken);

    /// <param name="onlyBotIds">Only these bots (tests share one database and the platform bot); null: every bot.</param>
    /// <param name="onlyOwnerTelegramIds">
    /// Only these owners hear about it (tests: every owner gets every alert, and each owner chat drains at Telegram's
    /// 1 message a second); null: every owner.
    /// </param>
    /// <returns>The bots the owners were alerted about now.</returns>
    public async Task<IReadOnlyList<long>> RunOnceAsync(
        IReadOnlyCollection<long>? onlyBotIds, IReadOnlyCollection<long>? onlyOwnerTelegramIds, CancellationToken cancellationToken)
    {
        List<(BotTarget Target, string Name)> bots;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<OshpazimDbContext>();
            var platform = services.GetRequiredService<PlatformBot>();
            var cookBots = await (
                    from bot in db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
                    join cook in db.Cooks.IgnoreQueryFilters([TenantFilter.Name]) on bot.CookId equals cook.Id
                    where bot.Status == CookBotStatus.Active
                    select new { bot.BotId, bot.CookId, bot.Username, cook.DisplayName })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            bots = [(platform.Target, await PlatformNameAsync(platform, cancellationToken))];
            bots.AddRange(cookBots.Select(bot => (new BotTarget(bot.BotId, bot.CookId), $"{bot.DisplayName} (@{bot.Username})")));
        }

        var alerted = new List<long>();
        foreach (var (target, name) in bots.Where(bot => onlyBotIds is null || onlyBotIds.Contains(bot.Target.BotId)))
        {
            try
            {
                if (await CheckAsync(target, name, onlyOwnerTelegramIds, cancellationToken))
                {
                    alerted.Add(target.BotId);
                }
            }
            catch (BotCallFailedException)
            {
                // Recorded in bot_errors by the gateway; the next run asks again.
            }
            catch (BotNotFoundException)
            {
                // The bot left cook_bots between the list and the call.
            }
        }

        return alerted;
    }

    /// <summary>
    /// The platform bot's <c>@username</c>, or a plain name when <c>getMe</c> fails (already in <c>bot_errors</c>):
    /// an unreachable platform bot must not stop the check of the cook bots.
    /// </summary>
    private static async Task<string> PlatformNameAsync(PlatformBot platform, CancellationToken cancellationToken)
    {
        try
        {
            return "@" + await platform.GetUsernameAsync(cancellationToken);
        }
        catch (BotCallFailedException)
        {
            return "Platforma boti";
        }
    }

    /// <summary>A short, token-free reason a <c>getWebhookInfo</c> call failed.</summary>
    private static string CheckErrorOf(BotCallFailedException exception) =>
        exception.ErrorCode is { } code
            ? $"{code.ToString(CultureInfo.InvariantCulture)} {exception.Description}".Trim()
            : exception.Description ?? "no_answer";

    /// <summary>One <c>webhook_checks</c> row per bot, replaced by every run.</summary>
    private static Task StoreAsync(
        OshpazimDbContext db,
        BotTarget target,
        DateTimeOffset now,
        int pending,
        DateTimeOffset? lastErrorAt,
        string? lastErrorMessage,
        bool urlMatches,
        string? checkError,
        CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO webhook_checks (bot_id, cook_id, checked_at, pending_update_count, last_error_at, last_error_message, url_matches, check_error)
            VALUES ({target.BotId}, {target.CookId}, {now}, {pending}, {lastErrorAt}, {lastErrorMessage}, {urlMatches}, {checkError})
            ON CONFLICT (bot_id) DO UPDATE SET
                cook_id = EXCLUDED.cook_id,
                checked_at = EXCLUDED.checked_at,
                pending_update_count = EXCLUDED.pending_update_count,
                last_error_at = EXCLUDED.last_error_at,
                last_error_message = EXCLUDED.last_error_message,
                url_matches = EXCLUDED.url_matches,
                check_error = EXCLUDED.check_error
            """,
            cancellationToken);

    /// <summary>
    /// <see cref="StoreAsync"/> that never throws: a failed write (database error) is logged and the run goes on with
    /// the next bot. Nothing but the bot id and the error type is logged.
    /// </summary>
    private async Task TryStoreAsync(
        OshpazimDbContext db,
        BotTarget target,
        DateTimeOffset now,
        int pending,
        DateTimeOffset? lastErrorAt,
        string? lastErrorMessage,
        bool urlMatches,
        string? checkError,
        CancellationToken cancellationToken)
    {
        try
        {
            await StoreAsync(db, target, now, pending, lastErrorAt, lastErrorMessage, urlMatches, checkError, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError("Webhook check of bot {BotId} not stored: {ErrorType}.", target.BotId, exception.GetType().Name);
        }
    }
    private async Task<bool> CheckAsync(
        BotTarget target, string name, IReadOnlyCollection<long>? onlyOwnerTelegramIds, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var now = time.GetUtcNow();
        var db = services.GetRequiredService<OshpazimDbContext>();
        var expectedUrl = services.GetRequiredService<MiniAppLinks>().WebhookFor(target.BotId);
        global::Telegram.Bot.Types.WebhookInfo info;
        try
        {
            info = await services.GetRequiredService<BotGateway>().CallAsync(
                target, null, "getWebhookInfo", (client, ct) => client.GetWebhookInfo(ct), cancellationToken);
        }
        catch (BotCallFailedException exception)
        {
            await TryStoreAsync(db, target, now, 0, null, null, false, CheckErrorOf(exception), cancellationToken);
            throw;
        }

        DateTimeOffset? lastErrorAt = info.LastErrorDate is { } date ? new DateTimeOffset(date, TimeSpan.Zero) : null;
        await TryStoreAsync(
            db, target, now, info.PendingUpdateCount, lastErrorAt, info.LastErrorMessage,
            expectedUrl is not null && string.Equals(info.Url, expectedUrl, StringComparison.Ordinal), null, cancellationToken);

        var recentError = info.LastErrorDate is { } errorAt && now - new DateTimeOffset(errorAt, TimeSpan.Zero) <= RecentError;
        if (info.PendingUpdateCount < PendingAlert && !recentError)
        {
            return false;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await AlertThrottles.TryTakeAsync(db, $"webhook:{target.BotId.ToString(CultureInfo.InvariantCulture)}", now, AlertInterval, cancellationToken))
        {
            return false;
        }

        var alerts = services.GetRequiredService<PlatformAlerts>();
        foreach (var owner in await services.GetRequiredService<OwnerBot>().OwnersAsync(cancellationToken))
        {
            if (onlyOwnerTelegramIds is null || onlyOwnerTelegramIds.Contains(owner.TelegramUserId))
            {
                await alerts.SendAsync(
                    owner.TelegramUserId,
                    owner.Language,
                    "owner.webhook_unhealthy",
                    null,
                    null,
                    cancellationToken,
                    ("bot", name),
                    ("pending", info.PendingUpdateCount.ToString(CultureInfo.InvariantCulture)),
                    ("error", recentError ? info.LastErrorMessage ?? "—" : "—"));
            }
        }
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        services.GetRequiredService<AfterCommit>().Run();
        logger.LogWarning(
            "Webhook of bot {BotId} unhealthy: {Pending} pending updates, recent error {RecentError}; owners alerted.",
            target.BotId, info.PendingUpdateCount, recentError);
        return true;
    }
}

/// <summary>Owner alerts that repeat at most once per interval, per event key (<c>alert_throttles</c>).</summary>
public static class AlertThrottles
{
    /// <summary>
    /// Claims the key for <paramref name="now"/> when it was never sent or last sent at least
    /// <paramref name="interval"/> ago; one atomic upsert, so two concurrent runs never both send. Use inside the
    /// transaction that queues the alert: a rollback releases the claim.
    /// </summary>
    public static async Task<bool> TryTakeAsync(
        OshpazimDbContext db, string key, DateTimeOffset now, TimeSpan interval, CancellationToken cancellationToken)
    {
        var staleBefore = now - interval;
        var taken = await db.Database.SqlQuery<string>(
                $"""
                INSERT INTO alert_throttles (key, sent_at) VALUES ({key}, {now})
                ON CONFLICT (key) DO UPDATE SET sent_at = EXCLUDED.sent_at
                WHERE alert_throttles.sent_at <= {staleBefore}
                RETURNING key AS "Value"
                """)
            .ToListAsync(cancellationToken);
        return taken.Count == 1;
    }
}
