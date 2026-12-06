using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram;

namespace Oshpazim.Api.Telegram.Provisioning;

/// <summary>
/// What every cook bot was last set up with (<c>settings.bot_links</c>): the public URLs and the command list
/// (<see cref="BotProvisioner.CookBotCommands"/>, comma-separated; null in a value stored before it was recorded).
/// </summary>
public sealed record BotLinks(string WebhookBaseUrl, string MiniAppUrl, string? Commands = null);

/// <summary>
/// A new public domain must reach cook bots that were set up with the old one: their set-up steps are done and stay
/// done, so nothing would send them the new webhook URL or Mini App button. On startup (before the first provisioning
/// round) the configured URLs are compared with the ones stored at the previous start; when they differ, every cook
/// bot's <see cref="BotSetupStepKind.Webhook"/> and <see cref="BotSetupStepKind.MenuButton"/> steps are reopened and
/// the provisioning worker applies them. A changed command list (a new command such as <c>/language</c>) reopens every
/// cook bot's <see cref="BotSetupStepKind.Commands"/> step the same way. The platform bot needs nothing:
/// <c>PlatformBotBootstrapper</c> registers its webhook and commands on every start.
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

    /// <summary>The command list as stored in <see cref="BotLinks.Commands"/>.</summary>
    public static string CommandList => string.Join(',', BotProvisioner.CookBotCommands);

    /// <summary>
    /// The steps to reopen on every cook bot. The first start has nothing stored: its bots are set up with the current
    /// URLs and commands anyway.
    /// </summary>
    public static IReadOnlyList<BotSetupStepKind> StepsToReopen(BotLinks? stored, BotLinks current)
    {
        if (stored is null)
        {
            return [];
        }

        var steps = new List<BotSetupStepKind>();
        if (stored.WebhookBaseUrl != current.WebhookBaseUrl || stored.MiniAppUrl != current.MiniAppUrl)
        {
            steps.AddRange(LinkSteps);
        }

        if (stored.Commands != current.Commands)
        {
            steps.Add(BotSetupStepKind.Commands);
        }

        return steps;
    }

    public static bool NeedsReopen(BotLinks? stored, BotLinks current) => StepsToReopen(stored, current).Count > 0;

    public async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        var current = new BotLinks(options.Value.WebhookBaseUrl, options.Value.MiniAppUrl, CommandList);
        var row = await db.Settings.SingleOrDefaultAsync(setting => setting.Key == SettingKey, cancellationToken);
        var stored = row is null ? null : JsonSerializer.Deserialize<BotLinks>(row.Value);

        var steps = StepsToReopen(stored, current);
        if (steps.Count > 0)
        {
            var botIds = await db.CookBots
                .IgnoreQueryFilters([TenantFilter.Name])
                .OrderBy(bot => bot.Id)
                .Select(bot => bot.BotId)
                .ToListAsync(cancellationToken);
            logger.LogInformation("Bot links changed: reopening {Steps} of {Count} cook bots.", string.Join(", ", steps), botIds.Count);
            await ReopenAsync(botIds, steps, cancellationToken);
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
    public Task ReopenAsync(IReadOnlyCollection<long> botIds, CancellationToken cancellationToken) =>
        ReopenAsync(botIds, LinkSteps, cancellationToken);

    /// <summary>Reopens <paramref name="steps"/> of <paramref name="botIds"/>, each bot under its lock in its own transaction.</summary>
    public async Task ReopenAsync(IReadOnlyCollection<long> botIds, IReadOnlyCollection<BotSetupStepKind> steps, CancellationToken cancellationToken)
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

            await setup.OpenAsync(bot, steps, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        afterCommit.Add(signal.Notify);
        afterCommit.Run();
    }
}
