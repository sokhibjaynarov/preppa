using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram.Bots;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace Oshpazim.Api.Telegram.Provisioning;

/// <summary>
/// Sets a cook bot up through the Bot API (SPEC "Oshpaz botini yaratish", step 5): name, descriptions, profile photo
/// (the cook's Telegram avatar), commands, Mini App menu button, privacy mode and the webhook with the bot's own
/// <c>secret_token</c>; then reads <c>has_main_web_app</c>. Every call is idempotent, so a failed run is simply
/// repeated. A rejected token marks the bot <c>token_revoked</c> until a <c>managed_bot</c> update brings a new one.
/// </summary>
public sealed class BotProvisioner(
    OshpazimDbContext db,
    BotGateway gateway,
    BotClients clients,
    BotTexts texts,
    MiniAppLinks links,
    PlatformAlerts alerts,
    TimeProvider time,
    ILogger<BotProvisioner> logger)
{
    /// <summary>Updates the bot receives: private messages and commands, buttons, group membership.</summary>
    public static readonly UpdateType[] CookBotUpdates = [UpdateType.Message, UpdateType.CallbackQuery, UpdateType.MyChatMember];

    private const string RussianCode = "ru";

    /// <returns>True when the bot is fully set up.</returns>
    public async Task<bool> ProvisionAsync(long botId, CancellationToken cancellationToken)
    {
        var row = await db.CookBots
            .IgnoreQueryFilters([TenantFilter.Name])
            .SingleOrDefaultAsync(bot => bot.BotId == botId, cancellationToken);
        if (row is not { Status: CookBotStatus.Active })
        {
            return false;
        }

        var cook = await (
                from candidate in db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
                join owner in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on candidate.OwnerUserId equals owner.Id
                where candidate.Id == row.CookId
                select new { candidate.DisplayName, owner.TelegramUserId })
            .SingleAsync(cancellationToken);
        var target = new BotTarget(botId, row.CookId);

        try
        {
            await ApplyProfileAsync(target, cook.DisplayName, cancellationToken);
            if (cook.TelegramUserId is long ownerTelegramId)
            {
                await ApplyPhotoAsync(target, ownerTelegramId, cancellationToken);
            }

            await ApplyCommandsAsync(target, cancellationToken);
            await gateway.CallAsync(
                target,
                null,
                "setMySettings",
                (client, ct) => client.SetMySettings(canJoinGroups: true, canReadAllGroupMessages: false, cancellationToken: ct),
                cancellationToken);

            if (links.WebhookFor(botId) is { } webhookUrl)
            {
                await gateway.CallAsync(
                    target,
                    null,
                    "setWebhook",
                    (client, ct) => client.SetWebhook(webhookUrl, allowedUpdates: CookBotUpdates, secretToken: row.WebhookSecret, cancellationToken: ct),
                    cancellationToken);
            }

            var me = await gateway.CallAsync(target, null, "getMe", (client, ct) => client.GetMe(ct), cancellationToken);
            row.HasMainWebApp = me.HasMainWebApp;
            row.ProfileSyncedAt = time.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);

            logger.LogInformation("Bot {BotId} of cook {CookId} set up.", botId, row.CookId);
            return true;
        }
        catch (BotCallFailedException exception) when (exception.IsUnauthorized)
        {
            row.Status = CookBotStatus.TokenRevoked;
            await db.SaveChangesAsync(cancellationToken);
            clients.Invalidate(botId);

            logger.LogWarning("Bot {BotId} of cook {CookId}: token rejected, bot marked token_revoked.", botId, row.CookId);
            await alerts.NotifyOwnersAsync(
                "owner.token_revoked", null, cancellationToken, ("cook", cook.DisplayName), ("username", row.Username));
            return false;
        }
        catch (BotCallFailedException exception)
        {
            logger.LogWarning(
                "Bot {BotId} of cook {CookId} not set up yet: {Method} failed ({ErrorCode}).",
                botId,
                row.CookId,
                exception.Method,
                exception.ErrorCode);
            return false;
        }
    }

    private async Task ApplyProfileAsync(BotTarget target, string name, CancellationToken cancellationToken)
    {
        await gateway.CallAsync(target, null, "setMyName", (client, ct) => client.SetMyName(name, cancellationToken: ct), cancellationToken);

        foreach (var (language, code) in new[] { (Language.Uz, (string?)null), (Language.Ru, RussianCode) })
        {
            var description = await texts.GetAsync("bot.description", language, target.CookId, cancellationToken, ("name", name));
            var shortDescription = await texts.GetAsync("bot.short_description", language, target.CookId, cancellationToken, ("name", name));
            await gateway.CallAsync(
                target, null, "setMyDescription", (client, ct) => client.SetMyDescription(description, code, ct), cancellationToken);
            await gateway.CallAsync(
                target, null, "setMyShortDescription", (client, ct) => client.SetMyShortDescription(shortDescription, code, ct), cancellationToken);
        }
    }

    private async Task ApplyCommandsAsync(BotTarget target, CancellationToken cancellationToken)
    {
        foreach (var (language, code) in new[] { (Language.Uz, (string?)null), (Language.Ru, RussianCode) })
        {
            var commands = new List<BotCommand>();
            foreach (var command in new[] { "start", "menu", "orders", "help" })
            {
                commands.Add(new BotCommand(command, await texts.GetAsync("cmd." + command, language, target.CookId, cancellationToken)));
            }

            await gateway.CallAsync(
                target, null, "setMyCommands", (client, ct) => client.SetMyCommands(commands, languageCode: code, cancellationToken: ct), cancellationToken);
        }

        if (links.IsConfigured)
        {
            var button = new MenuButtonWebApp
            {
                Text = await texts.GetAsync("bot.menu_button", Language.Uz, target.CookId, cancellationToken),
                WebApp = new WebAppInfo(links.For(target.BotId)),
            };
            await gateway.CallAsync(
                target, null, "setChatMenuButton", (client, ct) => client.SetChatMenuButton(menuButton: button, cancellationToken: ct), cancellationToken);
        }
    }

    /// <summary>
    /// The cook's Telegram avatar (read by the platform bot, which the cook has a chat with) becomes the bot's photo.
    /// Best effort: no avatar, or a refused photo (other than a rejected token), leaves the bot without one.
    /// </summary>
    private async Task ApplyPhotoAsync(BotTarget target, long ownerTelegramId, CancellationToken cancellationToken)
    {
        try
        {
            var photos = await gateway.CallAsync(
                clients.PlatformTarget,
                null,
                "getUserProfilePhotos",
                (client, ct) => client.GetUserProfilePhotos(ownerTelegramId, limit: 1, cancellationToken: ct),
                cancellationToken);
            if (photos.Photos is not [{ Length: > 0 } sizes, ..])
            {
                return;
            }

            var largest = sizes.MaxBy(size => size.Width)!;
            var file = await gateway.CallAsync(
                clients.PlatformTarget, null, "getFile", (client, ct) => client.GetFile(largest.FileId, ct), cancellationToken);
            if (file.FilePath is not { } path)
            {
                return;
            }

            using var image = new MemoryStream();
            await gateway.CallAsync(
                clients.PlatformTarget,
                null,
                "downloadFile",
                async (client, ct) =>
                {
                    await client.DownloadFile(path, image, ct);
                    return true;
                },
                cancellationToken);
            image.Position = 0;

            await gateway.CallAsync(
                target,
                null,
                "setMyProfilePhoto",
                (client, ct) => client.SetMyProfilePhoto(new InputProfilePhotoStatic { Photo = InputFile.FromStream(image, "photo.jpg") }, ct),
                cancellationToken);
        }
        catch (BotCallFailedException exception) when (!exception.IsUnauthorized || exception.Method != "setMyProfilePhoto")
        {
            logger.LogInformation(
                "Bot {BotId}: profile photo not set ({Method} failed with {ErrorCode}).",
                target.BotId,
                exception.Method,
                exception.ErrorCode);
        }
    }
}
