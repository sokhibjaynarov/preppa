using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Billing;
using Preppa.Api.Cooks;
using Preppa.Api.Telegram.Platform;
using Preppa.Api.Telegram.Provisioning;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;
using Telegram.Bot;
using Telegram.Bot.Types;

namespace Preppa.Api.Telegram.MenuPosts;

/// <summary>
/// Sends one pending menu post (SPEC "Menyu posti"). The post is claimed first (a lease on <c>next_attempt_at</c>), so
/// it is never sent twice at once; <c>message_id</c> is saved the moment Telegram answers. A transient failure (429
/// after the gateway's own retries, 5xx, no answer) leaves it pending with a growing delay; the fifth one, or a
/// permanent refusal (the bot is not in the group, the chat is gone, the bot's token is dead: <see cref="RevokedBots"/>),
/// fails it and tells the cook through the outbox.
/// An answer lost after Telegram took the post is no failure: it is posted, without a message id, and never edited.
/// Platform code: no tenant, every query and raw statement names the cook itself.
/// </summary>
public sealed class MenuPostSender(
    PreppaDbContext db,
    MenuPostRenderer renderer,
    BotGateway gateway,
    IImageStore images,
    ImageGate imageGate,
    PlatformAlerts alerts,
    CookMessenger cookMessenger,
    RevokedBots revoked,
    AfterCommit afterCommit,
    TimeProvider time,
    ILogger<MenuPostSender> logger)
{
    public const int MaxAttempts = 5;

    /// <summary>A claimed post is not picked up again before this, even if this process dies mid-send.</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    private static readonly GroupBotStatus[] Postable = [GroupBotStatus.Member, GroupBotStatus.Administrator];

    /// <summary>Delay before retry <paramref name="attempts"/> + 1: 30 s, 1 min, 2 min, 4 min.</summary>
    public static TimeSpan Backoff(int attempts) => TimeSpan.FromSeconds(30 * Math.Pow(2, attempts - 1));

    public async Task SendAsync(long postId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var post = await db.MenuPosts.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == postId, cancellationToken);
        if (post is null)
        {
            return;
        }

        var claimed = await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE menu_posts SET next_attempt_at = {now + Lease}
            WHERE id = {postId} AND cook_id = {post.CookId} AND status = 'pending'
              AND (next_attempt_at IS NULL OR next_attempt_at <= {now})
            """,
            cancellationToken);
        if (claimed == 0)
        {
            return;
        }

        var menu = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(row => row.Id == post.MenuId, cancellationToken);
        var group = await db.TgGroups.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(row => row.Id == post.GroupId, cancellationToken);
        if (menu.DeadlineAt <= now)
        {
            await FailAsync(post, group, "deadline", "deadline passed before sending", code: null, cancellationToken);
            return;
        }

        if (!Postable.Contains(group.BotStatus))
        {
            await FailAsync(post, group, "forbidden", "the bot is not in the group", code: null, cancellationToken);
            return;
        }

        var bot = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Id == group.CookBotId).Select(row => new { row.BotId, row.Status }).SingleAsync(cancellationToken);
        if (bot.Status != CookBotStatus.Active)
        {
            await FailAsync(post, group, "technical", "the bot's token no longer works", code: null, cancellationToken, technical: true);
            return;
        }

        var target = new BotTarget(bot.BotId, post.CookId);
        var rendered = await renderer.RenderAsync(post.MenuId, post.GroupId, cancellationToken);
        var photo = rendered.PhotoKeys.Count > 0 && rendered.Text.Length <= MenuPostRenderer.MaxCaption
            ? await JpegAsync(rendered.PhotoKeys, cancellationToken)
            : null;

        try
        {
            Message message;
            try
            {
                message = photo is null
                    ? await SendTextAsync(target, group.ChatId, rendered, cancellationToken)
                    : await gateway.CallAsync(target, group.ChatId, "sendPhoto", (client, token) =>
                        client.SendPhoto(group.ChatId, InputFile.FromStream(new MemoryStream(photo), "menu.jpg"), caption: rendered.Text,
                            replyMarkup: rendered.Markup, cancellationToken: token), cancellationToken);
            }
            catch (BotCallFailedException refused) when (photo is not null && refused.ErrorCode == 400)
            {
                // Many address groups let members send text but not media: the menu still goes out, as text.
                logger.LogWarning("Menu post {PostId}: photo refused ({Error}); posting text.", post.Id, Describe(refused));
                photo = null;
                message = await SendTextAsync(target, group.ChatId, rendered, cancellationToken);
            }

            await PostedAsync(message.MessageId, editsStoppedAt: null, error: null);
        }
        catch (BotCallFailedException lost) when (lost.WasTaken)
        {
            // The menu is in the group and its message id is gone with the answer. A post that keeps its first text is better
            // than the same menu twice, and "failed" would have the cook send it again.
            await PostedAsync(MenuPost.LostMessageId, time.GetUtcNow(), Describe(lost));
            logger.LogWarning("Menu post {PostId}: Telegram's answer was lost; the post is never edited.", post.Id);
        }
        catch (BotCallFailedException error) when (error.ErrorCode is 400 or 403 or 404)
        {
            var kind = PostFailures.Classify(error);
            if (kind == PostFailureKind.Technical)
            {
                // Our request was wrong: an Error (Sentry) and the owners, not the cook's fault.
                logger.LogError(
                    "Menu post {PostId} (menu {MenuId}, group {GroupId}) was refused: {Error}.",
                    post.Id, post.MenuId, post.GroupId, Describe(error));
            }

            await FailAsync(post, group, KindKey(kind), Describe(error), error.ErrorCode, cancellationToken, technical: kind == PostFailureKind.Technical);
        }
        catch (BotCallFailedException error)
        {
            if (error.IsUnauthorized && await revoked.ConfirmAsync(target, cancellationToken))
            {
                await FailAsync(post, group, "technical", Describe(error), error.ErrorCode, cancellationToken, technical: true);
                return;
            }

            var attempts = post.Attempts + 1;
            if (attempts >= MaxAttempts)
            {
                await FailAsync(post, group, "attempts", Describe(error), error.ErrorCode, cancellationToken, attempts);
                return;
            }

            await Posts(post).ExecuteUpdateAsync(set => set
                .SetProperty(row => row.Attempts, attempts)
                .SetProperty(row => row.NextAttemptAt, time.GetUtcNow() + Backoff(attempts))
                .SetProperty(row => row.Error, Describe(error)), CancellationToken.None);
        }
        catch (BotNotFoundException)
        {
            await FailAsync(post, group, "forbidden", "the cook's bot is gone", code: null, cancellationToken);
        }

        // At once: a later failure must never send this post again.
        Task PostedAsync(long messageId, DateTimeOffset? editsStoppedAt, string? error) => Posts(post).ExecuteUpdateAsync(set => set
            .SetProperty(row => row.Status, MenuPostStatus.Posted)
            .SetProperty(row => row.MessageId, (long?)messageId)
            .SetProperty(row => row.PostedAt, time.GetUtcNow())
            .SetProperty(row => row.LastText, rendered.Text)
            .SetProperty(row => row.HasPhoto, photo is not null)
            .SetProperty(row => row.EditsStoppedAt, editsStoppedAt)
            .SetProperty(row => row.Error, error)
            .SetProperty(row => row.NextAttemptAt, (DateTimeOffset?)null), CancellationToken.None);
    }

    private Task<Message> SendTextAsync(BotTarget target, long chatId, RenderedMenuPost rendered, CancellationToken cancellationToken) =>
        gateway.CallAsync(target, chatId, "sendMessage", (client, token) =>
            client.SendMessage(chatId, rendered.Text, replyMarkup: rendered.Markup, cancellationToken: token), cancellationToken);

    /// <summary>
    /// The stored WebP photo(s) as one JPEG for Telegram: the photo itself, or a collage of two to four dish photos
    /// (<see cref="PhotoCollage"/>). A photo that is gone from R2 or cannot be read is left out of the collage; null (a
    /// text post instead) when none can be had for any reason (R2 down or slow, bad stored files): the photo is never
    /// worth holding the menu back.
    /// </summary>
    private async Task<byte[]?> JpegAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken)
    {
        var stored = new List<byte[]>();
        foreach (var key in keys)
        {
            try
            {
                if (await images.GetAsync(key, cancellationToken) is { } bytes)
                {
                    stored.Add(bytes);
                }
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("Menu post photo {Key} unavailable ({ExceptionType}); leaving it out.", key, error.GetType().Name);
            }
        }

        if (stored.Count == 0)
        {
            return null;
        }

        try
        {
            return await imageGate.RunAsync(() => PhotoCollage.ToJpeg(stored), cancellationToken);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Menu post photos could not be combined ({ExceptionType}); posting text.", error.GetType().Name);
            return null;
        }
    }

    private static string KindKey(PostFailureKind kind) => kind switch
    {
        PostFailureKind.Forbidden => "forbidden",
        PostFailureKind.NotFound => "not_found",
        PostFailureKind.Upgraded => "upgraded",
        _ => "technical",
    };

    /// <summary>Fails the post and queues the cook's alert (and, for our own bug, the owners') in one transaction.</summary>
    private async Task FailAsync(
        MenuPost post, TgGroup group, string kind, string error, int? code, CancellationToken cancellationToken, int? attempts = null,
        bool technical = false)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await Posts(post).ExecuteUpdateAsync(set => set
            .SetProperty(row => row.Status, MenuPostStatus.Failed)
            .SetProperty(row => row.Error, error)
            .SetProperty(row => row.Attempts, attempts ?? post.Attempts)
            .SetProperty(row => row.NextAttemptAt, (DateTimeOffset?)null), cancellationToken);
        await cookMessenger.NotifyAsync(
            post.CookId,
            "cook.menu_post_failed." + kind,
            null,
            cancellationToken,
            ("group", group.Title),
            ("code", code?.ToString(CultureInfo.InvariantCulture) ?? "-"));
        if (technical)
        {
            var cook = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
                .Where(row => row.Id == post.CookId).Select(row => row.DisplayName).SingleAsync(cancellationToken);
            await alerts.NotifyOwnersAsync(
                "owner.menu_post_failed", null, cancellationToken, ("cook", cook), ("group", group.Title), ("error", error));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        afterCommit.Run();
        logger.LogWarning("Menu post {PostId} (menu {MenuId}, group {GroupId}) failed: {Kind}.", post.Id, post.MenuId, post.GroupId, kind);
    }

    /// <summary>Only Telegram's own error code and description: never anything that could carry the token.</summary>
    private static string Describe(BotCallFailedException error) =>
        $"{error.ErrorCode?.ToString(CultureInfo.InvariantCulture) ?? "no answer"}: {error.Description}";

    private IQueryable<MenuPost> Posts(MenuPost post) =>
        db.MenuPosts.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.Id == post.Id && row.CookId == post.CookId);

    /// <summary>
    /// Publish time of a scheduled menu: open it as a publish would (what was archived meanwhile leaves it), or return it to
    /// draft and tell the cook why: the account is suspended, its deadline already passed, or too little is left to sell.
    /// </summary>
    public async Task OpenScheduledAsync(long menuId, CancellationToken cancellationToken)
    {
        var cookId = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Id == menuId).Select(row => row.CookId).SingleAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // The cook before the menu, as in a publish: a suspend in progress (cook FOR UPDATE) is waited for and seen.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM cooks WHERE id = {cookId} FOR SHARE", cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM daily_menus WHERE id = {menuId} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        var menu = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(row => row.Id == menuId, cancellationToken);
        var now = time.GetUtcNow();
        if (menu.Status != MenuStatus.Scheduled || menu.PublishAt > now)
        {
            return;
        }

        var date = menu.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        var suspended = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .AnyAsync(cook => cook.Id == cookId && cook.Status == CookStatus.Suspended, cancellationToken);
        if (suspended)
        {
            // Suspended after scheduling: no new menu goes out (SPEC "Oshpaz holatlari"). An account notice: from the
            // platform bot, as billing is (SPEC "Oshpazga xabarlar qaysi botdan").
            await BackToDraftAsync(menu, cancellationToken);
            await alerts.NotifyCookAsync(cookId, "cook.menu_not_published_suspended", null, cancellationToken, ("date", date));
        }
        else if (menu.DeadlineAt <= now)
        {
            // The server was down past the deadline: never open a menu nobody can order from.
            await BackToDraftAsync(menu, cancellationToken);
            await cookMessenger.NotifyAsync(
                cookId,
                "cook.menu_not_published",
                null,
                cancellationToken,
                ("date", date),
                ("deadline", TashkentTime.TimeOfDay(menu.DeadlineAt).ToString("HH:mm", CultureInfo.InvariantCulture)));
        }
        else if (await CookMenuRows.PrepareToPublishAsync(db, menu, cancellationToken) is not null)
        {
            // Its dishes or sets were archived or taken off while it waited: a publish would refuse this menu now.
            await BackToDraftAsync(menu, cancellationToken);
            await cookMessenger.NotifyAsync(cookId, "cook.menu_not_published_no_items", null, cancellationToken, ("date", date));
        }
        else
        {
            menu.Status = MenuStatus.Open;
        }

        if (menu.Status == MenuStatus.Open)
        {
            await ChurnedCookAlert.QueueAsync(db, alerts, cookId, now, cancellationToken); // churned after it was scheduled
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        afterCommit.Run();
    }

    /// <summary>A scheduled menu that cannot open: a draft again, with nothing left to post.</summary>
    private async Task BackToDraftAsync(DailyMenu menu, CancellationToken cancellationToken)
    {
        menu.Status = MenuStatus.Draft;
        menu.PublishAt = null;
        await db.MenuPosts.IgnoreQueryFilters([TenantFilter.Name])
            .Where(post => post.MenuId == menu.Id && post.CookId == menu.CookId)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
