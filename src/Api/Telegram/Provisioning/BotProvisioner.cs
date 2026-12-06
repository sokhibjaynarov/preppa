using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram.Bots;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace Oshpazim.Api.Telegram.Provisioning;

/// <summary>
/// Applies a cook bot's open set-up steps (SPEC "Oshpaz botini yaratish" step 5): the webhook first, then name,
/// descriptions, profile photo (the photo sent at registration), commands, Mini App menu button and privacy mode.
/// Each step succeeds or fails on its own and a failed one waits longer before each retry; when all are done,
/// <c>has_main_web_app</c> is read and <c>profile_synced_at</c> set. A rejected token marks the bot
/// <c>token_revoked</c> until a <c>managed_bot</c> update brings a new one. Runs under the bot's lock, in one
/// transaction per bot.
/// </summary>
public sealed class BotProvisioner(
    OshpazimDbContext db,
    BotSetup setup,
    BotGateway gateway,
    BotClients clients,
    BotTexts texts,
    MiniAppLinks links,
    PlatformAlerts alerts,
    AfterCommit afterCommit,
    ImageUploads uploads,
    IImageStore images,
    ImageGate imageGate,
    TimeProvider time,
    ILogger<BotProvisioner> logger)
{
    /// <summary>Updates the bot receives: private messages and commands, buttons, group membership.</summary>
    public static readonly UpdateType[] CookBotUpdates = [UpdateType.Message, UpdateType.CallbackQuery, UpdateType.MyChatMember];

    /// <summary>
    /// A cook bot's command menu (SPEC "Buyruqlar"), each described by <c>cmd.&lt;command&gt;</c>. Changing the list reopens
    /// every cook bot's <see cref="BotSetupStepKind.Commands"/> step once (<see cref="BotLinksReconciler"/>).
    /// </summary>
    public static readonly string[] CookBotCommands = ["start", "menu", "orders", "language", "help"];

    private const string RussianCode = "ru";

    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan MaxRetry = TimeSpan.FromMinutes(10);

    /// <returns>True when the bot is fully set up.</returns>
    public async Task<bool> ProvisionAsync(long botId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await setup.LockAsync(botId, cancellationToken);

        var row = await db.CookBots
            .IgnoreQueryFilters([TenantFilter.Name])
            .SingleOrDefaultAsync(bot => bot.BotId == botId, cancellationToken);
        if (row is not { Status: CookBotStatus.Active } || row.ProfileSyncedAt is not null)
        {
            return row?.ProfileSyncedAt is not null;
        }

        var steps = await StepsAsync(row, cancellationToken);
        if (steps.Count == 0)
        {
            await setup.OpenAsync(row, BotSetup.AllSteps, cancellationToken);
            steps = await StepsAsync(row, cancellationToken);
        }

        var cook = await (
                from candidate in db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
                where candidate.Id == row.CookId
                select new CookProfile(candidate.Id, candidate.DisplayName, candidate.PhotoFileId, candidate.PhotoKey))
            .SingleAsync(cancellationToken);
        var target = new BotTarget(botId, row.CookId);
        var now = time.GetUtcNow();

        try
        {
            foreach (var step in steps.Where(step => step.DoneAt is null && step.NextAttemptAt <= now).OrderBy(step => step.Kind))
            {
                try
                {
                    await ApplyAsync(target, row, step.Kind, cook, cancellationToken);
                    step.DoneAt = time.GetUtcNow();
                    step.LastError = null;
                }
                catch (Exception exception) when (exception is BotCallFailedException { IsUnauthorized: false } or ProfileTextTooLongException
                    or Amazon.S3.AmazonS3Exception or HttpRequestException or ImageStoreUnavailableException)
                {
                    step.Attempts++;
                    step.LastError = Describe(exception);
                    step.NextAttemptAt = time.GetUtcNow() + RetryDelay(step.Attempts);
                    logger.LogWarning(
                        "Bot {BotId} of cook {CookId}: set-up step {Step} failed ({Error}); retrying later.",
                        botId,
                        row.CookId,
                        step.Kind,
                        step.LastError);
                }
            }

            if (steps.All(step => step.DoneAt is not null))
            {
                var me = await gateway.CallAsync(target, null, "getMe", (client, ct) => client.GetMe(ct), cancellationToken);
                row.HasMainWebApp = me.HasMainWebApp;
                row.ProfileSyncedAt = time.GetUtcNow();
                logger.LogInformation("Bot {BotId} of cook {CookId} set up.", botId, row.CookId);
            }
        }
        catch (BotCallFailedException exception) when (exception.IsUnauthorized)
        {
            row.Status = CookBotStatus.TokenRevoked;
            afterCommit.Add(() => clients.Invalidate(botId));
            logger.LogWarning("Bot {BotId} of cook {CookId}: token rejected, bot marked token_revoked.", botId, row.CookId);
            await alerts.NotifyOwnersAsync(
                "owner.token_revoked", null, cancellationToken, ("cook", cook.DisplayName), ("username", row.Username));
        }
        catch (BotCallFailedException)
        {
            // getMe failed: the steps stay done, the next round reads it again.
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        afterCommit.Run();
        return row.ProfileSyncedAt is not null;
    }

    private Task<List<CookBotSetupStep>> StepsAsync(CookBot row, CancellationToken cancellationToken) =>
        db.CookBotSetupSteps
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(step => step.CookBotId == row.Id)
            .ToListAsync(cancellationToken);

    private Task ApplyAsync(BotTarget target, CookBot row, BotSetupStepKind kind, CookProfile cook, CancellationToken cancellationToken) =>
        kind switch
        {
            BotSetupStepKind.Webhook => ApplyWebhookAsync(target, row, cancellationToken),
            BotSetupStepKind.Name => CallAsync(target, "setMyName", (client, ct) => client.SetMyName(Limit(cook.DisplayName, BotProfileLimits.Name, "name"), cancellationToken: ct), cancellationToken),
            BotSetupStepKind.Description => ApplyTextAsync(target, cook, "bot.description", BotProfileLimits.Description, "setMyDescription", (client, text, code, ct) => client.SetMyDescription(text, code, ct), cancellationToken),
            BotSetupStepKind.ShortDescription => ApplyTextAsync(target, cook, "bot.short_description", BotProfileLimits.ShortDescription, "setMyShortDescription", (client, text, code, ct) => client.SetMyShortDescription(text, code, ct), cancellationToken),
            BotSetupStepKind.Photo => ApplyPhotoAsync(target, cook, cancellationToken),
            BotSetupStepKind.Commands => ApplyCommandsAsync(target, cancellationToken),
            BotSetupStepKind.MenuButton => ApplyMenuButtonAsync(target, cancellationToken),
            BotSetupStepKind.Settings => CallAsync(target, "setMySettings", (client, ct) => client.SetMySettings(canJoinGroups: true, canReadAllGroupMessages: false, cancellationToken: ct), cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    private Task ApplyWebhookAsync(BotTarget target, CookBot row, CancellationToken cancellationToken)
    {
        if (links.WebhookFor(target.BotId) is not { } url)
        {
            // Telegram:WebhookBaseUrl is empty (no public origin): nothing to register.
            return Task.CompletedTask;
        }

        var secret = row.WebhookSecret;
        return CallAsync(
            target,
            "setWebhook",
            (client, ct) => client.SetWebhook(url, allowedUpdates: CookBotUpdates, secretToken: secret, cancellationToken: ct),
            cancellationToken);
    }

    private async Task ApplyTextAsync(
        BotTarget target,
        CookProfile cook,
        string key,
        int limit,
        string method,
        Func<ITelegramBotClient, string, string?, CancellationToken, Task> call,
        CancellationToken cancellationToken)
    {
        foreach (var (language, code) in new[] { (Language.Uz, (string?)null), (Language.Ru, RussianCode) })
        {
            var text = Limit(await texts.GetAsync(key, language, target.CookId, cancellationToken, ("name", cook.DisplayName)), limit, key);
            await CallAsync(target, method, (client, ct) => call(client, text, code, ct), cancellationToken);
        }
    }

    private async Task ApplyCommandsAsync(BotTarget target, CancellationToken cancellationToken)
    {
        foreach (var (language, code) in new[] { (Language.Uz, (string?)null), (Language.Ru, RussianCode) })
        {
            var commands = new List<BotCommand>();
            foreach (var command in CookBotCommands)
            {
                commands.Add(new BotCommand(command, await texts.GetAsync("cmd." + command, language, target.CookId, cancellationToken)));
            }

            await CallAsync(target, "setMyCommands", (client, ct) => client.SetMyCommands(commands, languageCode: code, cancellationToken: ct), cancellationToken);
        }
    }

    private async Task ApplyMenuButtonAsync(BotTarget target, CancellationToken cancellationToken)
    {
        if (!links.IsConfigured)
        {
            return;
        }

        var button = new MenuButtonWebApp
        {
            Text = await texts.GetAsync("bot.menu_button", Language.Uz, target.CookId, cancellationToken),
            WebApp = new WebAppInfo(links.For(target.BotId)),
        };
        await CallAsync(target, "setChatMenuButton", (client, ct) => client.SetChatMenuButton(menuButton: button, cancellationToken: ct), cancellationToken);
    }

    /// <summary>
    /// The bot's photo is the cook's photo in R2 (step 5, decision 8). The photo sent at registration (a file of the
    /// platform bot) is copied there first, as 800 px WebP in <c>cooks.photo_key</c>; then the stored photo goes to
    /// Telegram as JPEG. Without R2 (not configured) the registration photo goes to Telegram as it came. Every attempt,
    /// 429 retries included, uploads from a fresh stream. A cook without any photo has nothing to set.
    /// </summary>
    private async Task ApplyPhotoAsync(BotTarget target, CookProfile cook, CancellationToken cancellationToken)
    {
        var key = cook.PhotoKey;
        byte[]? registrationPhoto = null;
        if (key is null && cook.PhotoFileId is { } fileId)
        {
            registrationPhoto = await DownloadAsync(fileId, cancellationToken);
            key = await CopyToR2Async(cook.Id, registrationPhoto, cancellationToken);
        }

        byte[] photo;
        if (key is not null && await StoredAsync(key, cancellationToken) is { } stored)
        {
            photo = await imageGate.RunAsync(() => ImageProcessor.ToJpeg(stored), cancellationToken);
        }
        else if (registrationPhoto is not null)
        {
            photo = registrationPhoto;
        }
        else
        {
            return;
        }

        await CallAsync(
            target,
            "setMyProfilePhoto",
            (client, ct) => client.SetMyProfilePhoto(
                new InputProfilePhotoStatic { Photo = InputFile.FromStream(new MemoryStream(photo), "photo.jpg") }, ct),
            cancellationToken);
    }

    /// <summary>
    /// The stored photo; null when R2 is not configured (then there is no stored photo to read). A failing R2 is not
    /// "no photo": it propagates and the step retries.
    /// </summary>
    private async Task<byte[]?> StoredAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            return await images.GetAsync(key, cancellationToken);
        }
        catch (ImageStoreUnavailableException error) when (error.IsNotConfigured)
        {
            return null;
        }
    }

    private async Task<byte[]> DownloadAsync(string fileId, CancellationToken cancellationToken)
    {
        var file = await gateway.CallAsync(
            clients.PlatformTarget, null, "getFile", (client, ct) => client.GetFile(fileId, ct), cancellationToken);
        var path = file.FilePath ?? throw new BotCallFailedException("getFile", null, "no file path");
        return await gateway.CallAsync(
            clients.PlatformTarget,
            null,
            "downloadFile",
            async (client, ct) =>
            {
                using var buffer = new MemoryStream();
                await client.DownloadFile(path, buffer, ct);
                return buffer.ToArray();
            },
            cancellationToken);
    }

    /// <summary>
    /// Stores the registration photo in R2 and records its key, unless the cook set a photo in the panel meanwhile
    /// (that one wins). Null when R2 is not configured or the file is not an image we accept.
    /// </summary>
    private async Task<string?> CopyToR2Async(long cookId, byte[] photo, CancellationToken cancellationToken)
    {
        string key;
        try
        {
            key = await uploads.UploadAsync(new MemoryStream(photo), $"cooks/{cookId}/photo", cancellationToken);
        }
        catch (Exception exception) when (exception is ImageStoreUnavailableException { IsNotConfigured: true } or ImageRejectedException)
        {
            logger.LogWarning("Cook {CookId}: registration photo not copied to R2 ({ExceptionType}).", cookId, exception.GetType().Name);
            return null;
        }

        var recorded = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => cook.Id == cookId && cook.PhotoKey == null)
            .ExecuteUpdateAsync(set => set.SetProperty(cook => cook.PhotoKey, key), cancellationToken);
        if (recorded == 1)
        {
            return key;
        }

        await images.DeleteAsync(key, cancellationToken);
        return await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => cook.Id == cookId).Select(cook => cook.PhotoKey).SingleAsync(cancellationToken);
    }

    private Task CallAsync(BotTarget target, string method, Func<ITelegramBotClient, CancellationToken, Task> call, CancellationToken cancellationToken) =>
        gateway.CallAsync(target, null, method, call, cancellationToken);

    /// <summary>Profile text is checked when it is entered; this guards rows written before that check.</summary>
    private static string Limit(string text, int limit, string what) =>
        text.Length <= limit ? text : throw new ProfileTextTooLongException(what, text.Length, limit);

    private static string Describe(Exception exception) => exception switch
    {
        BotCallFailedException failed => string.Create(
            CultureInfo.InvariantCulture, $"{failed.ErrorCode?.ToString(CultureInfo.InvariantCulture) ?? "no answer"}: {failed.Description}"),
        _ => exception.Message,
    };

    /// <summary>2 s, 4 s, 8 s … up to 10 minutes.</summary>
    private static TimeSpan RetryDelay(int attempts) =>
        TimeSpan.FromTicks(Math.Min(FirstRetry.Ticks << Math.Min(attempts - 1, 20), MaxRetry.Ticks));

    private sealed record CookProfile(long Id, string DisplayName, string? PhotoFileId, string? PhotoKey);
}

/// <summary>A profile text longer than Telegram allows; the step waits for the cook to shorten it.</summary>
public sealed class ProfileTextTooLongException(string what, int length, int limit)
    : Exception($"too long: {what} has {length} characters, Telegram allows {limit}");
