using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Oshpazim.Api.Telegram.Provisioning;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram;
using Oshpazim.Infrastructure.Telegram.Bots;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;
using CookEntity = Oshpazim.Domain.Cooks.Cook;
using TelegramUser = Telegram.Bot.Types.User;

namespace Oshpazim.Api.Telegram.Platform;

/// <summary>
/// The <c>managed_bot</c> update (SPEC "Oshpaz botini yaratish", steps 4 and 7). Telegram sends it both when a bot
/// is created and when its token changes, and does not say which: a bot already in <c>cook_bots</c> gets its new
/// token, a new bot is linked to a cook. Platform code: no tenant. The token is fetched with
/// <c>getManagedBotToken</c>, encrypted at once and never logged.
/// </summary>
public sealed class ManagedBotHandler(
    OshpazimDbContext db,
    BotGateway gateway,
    BotClients clients,
    PlatformBot platform,
    IBotTokenProtector protector,
    ProvisioningSignal provisioning,
    PlatformAlerts alerts,
    BotTexts texts,
    TimeProvider time,
    ILogger<ManagedBotHandler> logger)
{
    public const string BindCallbackPrefix = "bind:";

    private const int MaxCookChoices = 10;

    private const int WebhookSecretBytes = 32;

    public async Task HandleAsync(ManagedBotUpdated update, CancellationToken cancellationToken)
    {
        var botId = update.Bot.Id;
        var username = update.Bot.Username ?? "";

        var existing = await db.CookBots
            .IgnoreQueryFilters([TenantFilter.Name])
            .SingleOrDefaultAsync(bot => bot.BotId == botId, cancellationToken);
        if (existing is not null)
        {
            await RefreshTokenAsync(existing, username, cancellationToken);
            return;
        }

        var creatorUserId = await db.Users
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.TelegramUserId == update.User.Id && user.DeletedAt == null)
            .Select(user => (long?)user.Id)
            .SingleOrDefaultAsync(cancellationToken);

        var cookId = await MatchCookAsync(creatorUserId, username, cancellationToken);
        if (cookId is long matched)
        {
            await LinkAsync(matched, botId, username, cancellationToken);
            return;
        }

        if (creatorUserId is long creator && await IsOwnerAsync(creator, cancellationToken))
        {
            await AskOwnerAsync(update.User.Id, botId, username, cancellationToken);
            return;
        }

        logger.LogWarning(
            "Managed bot {BotId} ignored: its creator {CreatorTelegramId} is neither a cook without a bot nor an owner.",
            botId,
            update.User.Id);
    }

    /// <summary>The owner's answer to "which cook is this bot for?" (<c>bind:&lt;botId&gt;:&lt;cookId&gt;</c>).</summary>
    public async Task BindAsync(TelegramUser from, string data, CancellationToken cancellationToken)
    {
        var parts = data[BindCallbackPrefix.Length..].Split(':');
        if (parts.Length != 2
            || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var botId)
            || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var cookId))
        {
            return;
        }

        var userId = await db.Users
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.TelegramUserId == from.Id && user.DeletedAt == null)
            .Select(user => (long?)user.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (userId is not long id || !await IsOwnerAsync(id, cancellationToken))
        {
            logger.LogWarning("Managed bot bind for bot {BotId} rejected: {TelegramId} is not an owner.", botId, from.Id);
            return;
        }

        if (await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(
                bot => bot.BotId == botId || bot.CookId == cookId, cancellationToken))
        {
            logger.LogInformation("Managed bot bind for bot {BotId} ignored: bot or cook {CookId} already linked.", botId, cookId);
            return;
        }

        var token = await FetchTokenAsync(botId, cancellationToken);
        if (token is null)
        {
            return;
        }

        var me = await gateway.CallAsync(
            clients.Create(token), new BotTarget(botId, cookId), null, "getMe", (client, ct) => client.GetMe(ct), cancellationToken);
        if (await StoreAsync(cookId, botId, me.Username ?? "", token, cancellationToken))
        {
            var cookName = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
                .Where(cook => cook.Id == cookId).Select(cook => cook.DisplayName).SingleAsync(cancellationToken);
            await alerts.NotifyOwnersAsync("owner.bot_bound", null, cancellationToken, ("username", me.Username ?? ""), ("name", cookName));
        }
    }

    private async Task RefreshTokenAsync(CookBot bot, string username, CancellationToken cancellationToken)
    {
        var token = await FetchTokenAsync(bot.BotId, cancellationToken);
        if (token is null)
        {
            return;
        }

        bot.TokenEncrypted = protector.Protect(bot.BotId, token);
        if (username.Length > 0)
        {
            bot.Username = username;
        }

        bot.Status = CookBotStatus.Active;
        bot.ProfileSyncedAt = null;
        await db.SaveChangesAsync(cancellationToken);

        clients.Invalidate(bot.BotId);
        provisioning.Notify();
        logger.LogInformation("Managed bot {BotId} of cook {CookId}: token refreshed.", bot.BotId, bot.CookId);
    }

    private async Task LinkAsync(long cookId, long botId, string username, CancellationToken cancellationToken)
    {
        var token = await FetchTokenAsync(botId, cancellationToken);
        if (token is not null)
        {
            await StoreAsync(cookId, botId, username, token, cancellationToken);
        }
    }

    /// <returns>False when the bot or the cook got linked concurrently (unique bot_id or cook_id).</returns>
    private async Task<bool> StoreAsync(long cookId, long botId, string username, string token, CancellationToken cancellationToken)
    {
        db.CookBots.Add(new CookBot
        {
            CookId = cookId,
            BotId = botId,
            Username = username,
            TokenEncrypted = protector.Protect(botId, token),
            WebhookSecret = Base64UrlSecret(),
            Status = CookBotStatus.Active,
            CreatedAt = time.GetUtcNow(),
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            logger.LogInformation("Managed bot {BotId} not linked to cook {CookId}: already linked.", botId, cookId);
            return false;
        }

        provisioning.Notify();
        logger.LogInformation("Managed bot {BotId} linked to cook {CookId}.", botId, cookId);

        await alerts.NotifyCookAsync(
            cookId,
            "platform.bot_ready",
            async (language, ct) => new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl(
                await texts.GetAsync("platform.add_to_group_button", language, cookId, ct), AddToGroupLink(username))),
            cancellationToken,
            ("username", username));
        return true;
    }

    /// <summary>
    /// The managed bot's token. A 4xx (not the manager, bot deleted) is final and already in <c>bot_errors</c>:
    /// the update is dropped. Network errors and 5xx throw, so Telegram redelivers the update.
    /// </summary>
    private async Task<string?> FetchTokenAsync(long botId, CancellationToken cancellationToken)
    {
        try
        {
            return await gateway.CallAsync(
                platform.Target,
                null,
                "getManagedBotToken",
                (client, ct) => client.GetManagedBotToken(botId, ct),
                cancellationToken);
        }
        catch (BotCallFailedException exception) when (exception.ErrorCode is >= 400 and < 500)
        {
            logger.LogWarning("Managed bot {BotId}: token not available ({ErrorCode}).", botId, exception.ErrorCode);
            return null;
        }
    }

    /// <summary>(a) the creator's own cook without a bot; (b) a cook without a bot whose suggested username it took.</summary>
    private async Task<long?> MatchCookAsync(long? creatorUserId, string username, CancellationToken cancellationToken)
    {
        var withoutBot = CooksWithoutBot();

        if (creatorUserId is long creator)
        {
            var own = await withoutBot
                .Where(cook => cook.OwnerUserId == creator)
                .Select(cook => cook.Id)
                .Take(2)
                .ToListAsync(cancellationToken);
            if (own.Count == 1)
            {
                return own[0];
            }
        }

        if (username.Length == 0)
        {
            return null;
        }

        var lower = username.ToLowerInvariant();
        var byUsername = await withoutBot
            .Where(cook => cook.RequestedBotUsername != null && cook.RequestedBotUsername.ToLower() == lower)
            .Select(cook => cook.Id)
            .Take(2)
            .ToListAsync(cancellationToken);
        return byUsername.Count == 1 ? byUsername[0] : null;
    }

    private async Task AskOwnerAsync(long ownerTelegramId, long botId, string username, CancellationToken cancellationToken)
    {
        var choices = await CooksWithoutBot()
            .OrderByDescending(cook => cook.Id)
            .Take(MaxCookChoices)
            .Select(cook => new { cook.Id, cook.DisplayName })
            .ToListAsync(cancellationToken);

        var language = await db.Users
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.TelegramUserId == ownerTelegramId)
            .Select(user => user.Language)
            .SingleOrDefaultAsync(cancellationToken);

        if (choices.Count == 0)
        {
            await alerts.SendAsync(ownerTelegramId, language, "owner.no_cook_for_bot", null, null, cancellationToken, ("username", username));
            return;
        }

        var botText = botId.ToString(CultureInfo.InvariantCulture);
        var markup = new InlineKeyboardMarkup(choices.Select(cook => new[]
        {
            InlineKeyboardButton.WithCallbackData(
                cook.DisplayName,
                BindCallbackPrefix + botText + ":" + cook.Id.ToString(CultureInfo.InvariantCulture)),
        }));
        await alerts.SendAsync(
            ownerTelegramId, language, "owner.unmatched_bot", (_, _) => Task.FromResult<InlineKeyboardMarkup?>(markup), null, cancellationToken, ("username", username));
    }

    private IQueryable<CookEntity> CooksWithoutBot()
    {
        var cookBots = db.CookBots.IgnoreQueryFilters([TenantFilter.Name]);
        return db.Cooks
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => !cookBots.Any(bot => bot.CookId == cook.Id));
    }

    private Task<bool> IsOwnerAsync(long userId, CancellationToken cancellationToken) =>
        db.AdminUsers.AnyAsync(admin => admin.UserId == userId && admin.Role == AdminRole.Owner, cancellationToken);

    public static string AddToGroupLink(string botUsername) => $"https://t.me/{botUsername}?startgroup=oshpazim";

    private static string Base64UrlSecret() =>
        System.Buffers.Text.Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(WebhookSecretBytes));
}
