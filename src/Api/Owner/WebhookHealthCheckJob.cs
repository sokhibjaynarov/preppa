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

    private async Task<bool> CheckAsync(
        BotTarget target, string name, IReadOnlyCollection<long>? onlyOwnerTelegramIds, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var info = await services.GetRequiredService<BotGateway>().CallAsync(
            target, null, "getWebhookInfo", (client, ct) => client.GetWebhookInfo(ct), cancellationToken);

        var now = time.GetUtcNow();
        var recentError = info.LastErrorDate is { } errorAt && now - new DateTimeOffset(errorAt, TimeSpan.Zero) <= RecentError;
        if (info.PendingUpdateCount < PendingAlert && !recentError)
        {
            return false;
        }

        var db = services.GetRequiredService<OshpazimDbContext>();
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
