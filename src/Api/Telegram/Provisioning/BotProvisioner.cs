using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Preppa.Domain.Cooks;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace Preppa.Api.Telegram.Provisioning;

/// <summary>
/// Applies a cook bot's open set-up steps (SPEC "Oshpaz botini yaratish" step 5): the webhook first, then name,
/// descriptions, profile photo (the photo sent at registration), commands, Mini App menu button and privacy mode.
/// Each step succeeds or fails on its own and a failed one waits longer before each retry; when all are done,
/// <c>has_main_web_app</c> is read and <c>profile_synced_at</c> set. A rejected token marks the bot
/// <c>token_revoked</c> (<see cref="RevokedBots"/>) until a <c>managed_bot</c> update brings a new one.
/// Telegram and R2 are asked with no transaction open and no lock held, because an answer may take a minute and the
/// cook must not wait for it: a step is claimed and its outcome written in two short transactions under the bot's lock.
/// A step reopened in between (<see cref="BotSetup.OpenAsync"/>: the cook changed the name, a new token came) stays
/// open, so what changed meanwhile is sent too.
/// </summary>
public sealed class BotProvisioner(
    PreppaDbContext db,
    BotSetup setup,
    BotGateway gateway,
    BotClients clients,
    BotTexts texts,
    MiniAppLinks links,
    RevokedBots revoked,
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

    /// <summary>
    /// How long a started step is left alone when nothing more is heard of it (the API stopped in the middle); then it is
    /// tried again.
    /// </summary>
    public static readonly TimeSpan StepLease = TimeSpan.FromMinutes(2);

    private const string RussianCode = "ru";

    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan MaxRetry = TimeSpan.FromMinutes(10);

    /// <summary>One round: every due step once, then, when none is open any more, the final <c>getMe</c>.</summary>
    /// <returns>True when the bot is fully set up.</returns>
    public async Task<bool> ProvisionAsync(long botId, CancellationToken cancellationToken)
    {
        var tried = new HashSet<BotSetupStepKind>();
        while (await StartStepAsync(botId, tried, cancellationToken) is { } step)
        {
            tried.Add(step.Kind);
            string? error = null;
            try
            {
                await ApplyAsync(step, cancellationToken);
            }
            catch (Exception exception) when (exception is BotCallFailedException or ProfileTextTooLongException
                or Amazon.S3.AmazonS3Exception or HttpRequestException or ImageStoreUnavailableException)
            {
                if (exception is BotCallFailedException { IsUnauthorized: true } && await revoked.ConfirmAsync(step.Bot, cancellationToken))
                {
                    return false;
                }

                error = Describe(exception);
            }

            await EndStepAsync(step, error, cancellationToken);
        }

        return await CompleteAsync(botId, cancellationToken);
    }

    /// <summary>
    /// The first due step not <paramref name="tried"/> in this round, taken for <see cref="StepLease"/>, with what it needs
    /// as it is now. Null when there is none, or the bot is not to be set up.
    /// </summary>
    private async Task<StartedStep?> StartStepAsync(long botId, HashSet<BotSetupStepKind> tried, CancellationToken cancellationToken)
    {
        await using var transaction = await LockedAsync(botId, cancellationToken);
        var bot = await BotAsync(botId, cancellationToken);
        if (bot is not { Status: CookBotStatus.Active, ProfileSyncedAt: null })
        {
            return null;
        }

        var steps = await StepsAsync(bot, cancellationToken);
        if (steps.Count == 0)
        {
            await setup.OpenAsync(bot, BotSetup.AllSteps, cancellationToken);
            steps = await StepsAsync(bot, cancellationToken);
        }

        var now = time.GetUtcNow();
        var step = steps
            .Where(step => step.DoneAt is null && step.NextAttemptAt <= now && !tried.Contains(step.Kind))
            .MinBy(step => step.Kind);
        if (step is null)
        {
            return null;
        }

        // Microseconds, as PostgreSQL keeps them: EndStepAsync compares the value it reads back with this one.
        var lease = now + StepLease;
        step.NextAttemptAt = lease.AddTicks(-(lease.Ticks % TimeSpan.TicksPerMicrosecond));
        var cook = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(candidate => candidate.Id == bot.CookId)
            .Select(candidate => new CookProfile(candidate.Id, candidate.DisplayName, candidate.PhotoFileId, candidate.PhotoKey))
            .SingleAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new StartedStep(step.Id, step.Kind, step.NextAttemptAt, new BotTarget(botId, bot.CookId), bot.WebhookSecret, cook);
    }

    /// <summary>Records how a step ended, unless it was reopened while its call was on its way: then it stays open and due.</summary>
    private async Task EndStepAsync(StartedStep started, string? error, CancellationToken cancellationToken)
    {
        await using var transaction = await LockedAsync(started.Bot.BotId, cancellationToken);
        var step = await db.CookBotSetupSteps.IgnoreQueryFilters([TenantFilter.Name])
            .SingleOrDefaultAsync(row => row.Id == started.StepId, cancellationToken);
        if (step is not { DoneAt: null } || step.NextAttemptAt != started.Lease)
        {
            return;
        }

        var now = time.GetUtcNow();
        step.LastError = error;
        if (error is null)
        {
            step.DoneAt = now;
        }
        else
        {
            step.Attempts++;
            step.NextAttemptAt = now + RetryDelay(step.Attempts);
            logger.LogWarning(
                "Bot {BotId} of cook {CookId}: set-up step {Step} failed ({Error}); retrying later.",
                started.Bot.BotId,
                started.Bot.CookId,
                started.Kind,
                error);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Once every step is done: reads <c>has_main_web_app</c> and marks the bot synced, unless a step was reopened while
    /// Telegram answered. A failed <c>getMe</c> leaves the steps done; the next round asks again.
    /// </summary>
    private async Task<bool> CompleteAsync(long botId, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var bot = await BotAsync(botId, cancellationToken);
        if (bot is not { Status: CookBotStatus.Active, ProfileSyncedAt: null } || !await EveryStepDoneAsync(bot, cancellationToken))
        {
            return bot?.ProfileSyncedAt is not null;
        }

        var target = new BotTarget(botId, bot.CookId);
        bool? hasMainWebApp;
        try
        {
            hasMainWebApp = (await gateway.CallAsync(target, null, "getMe", (client, ct) => client.GetMe(ct), cancellationToken)).HasMainWebApp;
        }
        catch (BotCallFailedException exception)
        {
            if (exception.IsUnauthorized)
            {
                await revoked.ConfirmAsync(target, cancellationToken);
            }

            return false;
        }

        await using var transaction = await LockedAsync(botId, cancellationToken);
        bot = await BotAsync(botId, cancellationToken);
        if (bot is not { Status: CookBotStatus.Active, ProfileSyncedAt: null } || !await EveryStepDoneAsync(bot, cancellationToken))
        {
            return bot?.ProfileSyncedAt is not null;
        }

        bot.HasMainWebApp = hasMainWebApp;
        bot.ProfileSyncedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Bot {BotId} of cook {CookId} set up.", botId, bot.CookId);
        return true;
    }

    /// <summary>A short transaction under the bot's lock, over a context that remembers nothing read before the lock.</summary>
    private async Task<IDbContextTransaction> LockedAsync(long botId, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await setup.LockAsync(botId, cancellationToken);
        return transaction;
    }

    private Task<CookBot?> BotAsync(long botId, CancellationToken cancellationToken) =>
        db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).SingleOrDefaultAsync(bot => bot.BotId == botId, cancellationToken);

    private Task<List<CookBotSetupStep>> StepsAsync(CookBot bot, CancellationToken cancellationToken) =>
        db.CookBotSetupSteps
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(step => step.CookBotId == bot.Id)
            .ToListAsync(cancellationToken);

    private Task<bool> EveryStepDoneAsync(CookBot bot, CancellationToken cancellationToken) =>
        db.CookBotSetupSteps.IgnoreQueryFilters([TenantFilter.Name])
            .Where(step => step.CookBotId == bot.Id)
            .GroupBy(step => step.CookBotId)
            .Select(steps => steps.All(step => step.DoneAt != null))
            .SingleOrDefaultAsync(cancellationToken);

    private Task ApplyAsync(StartedStep step, CancellationToken cancellationToken) =>
        step.Kind switch
        {
            BotSetupStepKind.Webhook => ApplyWebhookAsync(step.Bot, step.WebhookSecret, cancellationToken),
            BotSetupStepKind.Name => CallAsync(step.Bot, "setMyName", (client, ct) => client.SetMyName(Limit(step.Cook.DisplayName, BotProfileLimits.Name, "name"), cancellationToken: ct), cancellationToken),
            BotSetupStepKind.Description => ApplyTextAsync(step.Bot, step.Cook, "bot.description", BotProfileLimits.Description, "setMyDescription", (client, text, code, ct) => client.SetMyDescription(text, code, ct), cancellationToken),
            BotSetupStepKind.ShortDescription => ApplyTextAsync(step.Bot, step.Cook, "bot.short_description", BotProfileLimits.ShortDescription, "setMyShortDescription", (client, text, code, ct) => client.SetMyShortDescription(text, code, ct), cancellationToken),
            BotSetupStepKind.Photo => ApplyPhotoAsync(step.Bot, step.Cook, cancellationToken),
            BotSetupStepKind.Commands => ApplyCommandsAsync(step.Bot, cancellationToken),
            BotSetupStepKind.MenuButton => ApplyMenuButtonAsync(step.Bot, cancellationToken),
            BotSetupStepKind.Settings => CallAsync(step.Bot, "setMySettings", (client, ct) => client.SetMySettings(canJoinGroups: true, canReadAllGroupMessages: false, cancellationToken: ct), cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(step), step.Kind, null),
        };

    private Task ApplyWebhookAsync(BotTarget target, string secret, CancellationToken cancellationToken)
    {
        if (links.WebhookFor(target.BotId) is not { } url)
        {
            // Telegram:WebhookBaseUrl is empty (no public origin): nothing to register.
            return Task.CompletedTask;
        }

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

    /// <param name="Lease">The step's <c>next_attempt_at</c> as this claim wrote it: another value means it was reopened.</param>
    private sealed record StartedStep(
        long StepId, BotSetupStepKind Kind, DateTimeOffset Lease, BotTarget Bot, string WebhookSecret, CookProfile Cook);
}

/// <summary>A profile text longer than Telegram allows; the step waits for the cook to shorten it.</summary>
public sealed class ProfileTextTooLongException(string what, int length, int limit)
    : Exception($"too long: {what} has {length} characters, Telegram allows {limit}");
