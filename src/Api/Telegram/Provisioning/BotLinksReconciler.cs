using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram;

namespace Oshpazim.Api.Telegram.Provisioning;

/// <summary>The public URLs every cook bot was last set up with (<c>settings.bot_links</c>).</summary>
public sealed record BotLinks(string WebhookBaseUrl, string MiniAppUrl);

/// <summary>
/// A new public domain must reach cook bots that were set up with the old one: their set-up steps are done and stay
/// done, so nothing would send them the new webhook URL or Mini App button. On startup (before the first provisioning
/// round) the configured URLs are compared with the ones stored at the previous start; when they differ, every cook
/// bot's <see cref="BotSetupStepKind.Webhook"/> and <see cref="BotSetupStepKind.MenuButton"/> steps are reopened and
/// the provisioning worker applies them. The platform bot needs nothing: <c>PlatformBotBootstrapper</c> registers its
/// webhook on every start.
/// </summary>
public sealed class BotLinksReconciler(
    OshpazimDbContext db,
    BotSetup setup,
    AfterCommit afterCommit,
    ProvisioningSignal signal,
    IOptions<TelegramOptions> options,
    TimeProvider time,
    ILogger<BotLinksReconciler> logger)
{
    public const string SettingKey = "bot_links";

    private static readonly BotSetupStepKind[] LinkSteps = [BotSetupStepKind.Webhook, BotSetupStepKind.MenuButton];

    /// <summary>The first start has nothing stored: its bots are set up with the current URLs anyway.</summary>
    public static bool NeedsReopen(BotLinks? stored, BotLinks current) => stored is not null && stored != current;

    public async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        var current = new BotLinks(options.Value.WebhookBaseUrl, options.Value.MiniAppUrl);
        var row = await db.Settings.SingleOrDefaultAsync(setting => setting.Key == SettingKey, cancellationToken);
        var stored = row is null ? null : JsonSerializer.Deserialize<BotLinks>(row.Value);

        if (NeedsReopen(stored, current))
        {
            var botIds = await db.CookBots
                .IgnoreQueryFilters([TenantFilter.Name])
                .OrderBy(bot => bot.Id)
                .Select(bot => bot.BotId)
                .ToListAsync(cancellationToken);
            logger.LogInformation("Public URLs changed: reopening the webhook and menu button of {Count} cook bots.", botIds.Count);
            await ReopenAsync(botIds, cancellationToken);
        }

        // Stored last: when the reopening stops half-way, the next start reopens every bot again (harmless).
        if (stored != current)
        {
            var value = JsonSerializer.Serialize(current);
            if (row is null)
            {
                db.Settings.Add(new Setting { Key = SettingKey, Value = value, CreatedAt = time.GetUtcNow() });
            }
            else
            {
                row.Value = value;
            }

            await db.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>Reopens <paramref name="botIds"/>' link steps, each bot under its lock in its own transaction.</summary>
    public async Task ReopenAsync(IReadOnlyCollection<long> botIds, CancellationToken cancellationToken)
    {
        foreach (var botId in botIds)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await setup.LockAsync(botId, cancellationToken);
            var bot = await db.CookBots
                .IgnoreQueryFilters([TenantFilter.Name])
                .SingleOrDefaultAsync(row => row.BotId == botId, cancellationToken);
            if (bot is null)
            {
                continue;
            }

            await setup.OpenAsync(bot, LinkSteps, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        afterCommit.Add(signal.Notify);
        afterCommit.Run();
    }
}
