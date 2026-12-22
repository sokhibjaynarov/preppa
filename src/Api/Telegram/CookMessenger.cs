using Microsoft.EntityFrameworkCore;
using Preppa.Api.Deadlines;
using Preppa.Api.Telegram.Outbox;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain.Cooks;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;
using Telegram.Bot.Types.ReplyMarkups;

namespace Preppa.Api.Telegram;

/// <summary>
/// The cook's day-to-day messages (SPEC "Telegram bot" → "Oshpazga xabarlar qaysi botdan"; owner, 2026-12-07): the
/// deadline summary, the 30-minute state, late and new orders, a new payment receipt, menu post and group notices, the
/// replies to <c>/today</c> and <c>/summary</c>. They go from the cook's own bot when it may write to the cook (active,
/// <c>cook_chat_access</c>), with the platform bot as the row's fallback (<see cref="OutboxSender"/> moves the row on a
/// 403, 400 "chat not found", 401 or used-up attempts); otherwise from the platform bot, followed at most once a day by a one-line hint with an "open the bot"
/// button. Billing, registration and owner messages do not come here: they stay on <see cref="PlatformAlerts"/>.
/// Queued in the caller's transaction (<see cref="BotOutbox"/>).
/// </summary>
public sealed class CookMessenger(
    PreppaDbContext db, BotTexts texts, BotOutbox outbox, PlatformBot platform, SupportContact support, TimeProvider time)
{
    /// <summary>How often the platform bot repeats the hint.</summary>
    public static readonly TimeSpan HintInterval = TimeSpan.FromHours(24);

    /// <summary>The start parameter of the cook's "open your bot" link (<c>t.me/&lt;bot&gt;?start=cook</c>).</summary>
    public const string StartPayload = "cook";

    /// <summary>The cook's owner and their bot as this messenger reaches them, or null with no Telegram id.</summary>
    public async Task<CookChat?> ChatAsync(long cookId, CancellationToken cancellationToken)
    {
        // Platform code (webhooks, jobs): no tenant, so the cook is named explicitly.
        var owner = await (
                from cook in db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
                join user in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on cook.OwnerUserId equals user.Id
                where cook.Id == cookId && user.TelegramUserId != null && user.DeletedAt == null
                select new { TelegramUserId = user.TelegramUserId!.Value, user.Language, cook.DisplayName })
            .SingleOrDefaultAsync(cancellationToken);
        if (owner is null)
        {
            return null;
        }

        var bot = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).Linked()
            .Where(row => row.CookId == cookId)
            .Select(row => new { row.BotId, row.Username, row.Status, row.CookChatAccess })
            .SingleOrDefaultAsync(cancellationToken);
        return new CookChat(
            cookId, owner.TelegramUserId, owner.Language, owner.DisplayName, bot?.BotId, bot?.Username, bot?.Status, bot?.CookChatAccess ?? false);
    }

    /// <summary>
    /// Rendered texts, in order, then (through the platform bot only) the daily hint. A text longer than Telegram takes
    /// goes in parts; the buttons are under the last one.
    /// </summary>
    /// <param name="expiresAt">After this moment the texts mean nothing and are not sent (<see cref="BotOutbox.Send"/>).</param>
    public async Task SendAsync(
        CookChat chat,
        IReadOnlyList<string> messages,
        CancellationToken cancellationToken,
        ReplyMarkup? markup = null,
        OutboxFailureAlert? failureAlert = null,
        DateTimeOffset? expiresAt = null)
    {
        var parts = messages.SelectMany(DeadlineSummary.Split).ToList();
        for (var i = 0; i < parts.Count; i++)
        {
            outbox.Send(
                chat.Direct ? chat.BotId!.Value : platform.Id,
                chat.TelegramUserId,
                parts[i],
                i == parts.Count - 1 ? markup : null,
                failureAlert,
                fallbackBotId: chat.Direct ? platform.Id : null,
                expiresAt: expiresAt);
        }

        if (!chat.Direct)
        {
            await HintAsync(chat, chat.Status is CookBotStatus.Active ? CookHint.Start : CookHint.Broken, cancellationToken);
        }
    }

    public Task SendAsync(
        CookChat chat, string text, CancellationToken cancellationToken, ReplyMarkup? markup = null, DateTimeOffset? expiresAt = null) =>
        SendAsync(chat, [text], cancellationToken, markup, expiresAt: expiresAt);

    /// <summary>A template in the cook's language, with optional buttons; nothing when the cook has no Telegram id.</summary>
    public Task NotifyAsync(
        long cookId,
        string key,
        MarkupFactory? markup,
        CancellationToken cancellationToken,
        params (string Name, string Value)[] values) =>
        NotifyAsync(cookId, key, markup, _ => values, cancellationToken);

    /// <summary>
    /// <see cref="NotifyAsync(long, string, MarkupFactory?, CancellationToken, (string Name, string Value)[])"/> with values
    /// that depend on the cook's language (an amount: <c>DeadlineSummary.Format</c>).
    /// </summary>
    public async Task NotifyAsync(
        long cookId,
        string key,
        MarkupFactory? markup,
        Func<Language, (string Name, string Value)[]> values,
        CancellationToken cancellationToken)
    {
        if (await ChatAsync(cookId, cancellationToken) is not { } chat)
        {
            return;
        }

        var text = await texts.GetAsync(key, chat.Language, cookId, cancellationToken, values(chat.Language));
        var buttons = markup is null ? null : await markup(chat.Language, cancellationToken);
        await SendAsync(chat, [text], cancellationToken, buttons);
    }

    /// <summary>
    /// "Xabarlar endi botingizdan keladi…" (with the open-the-bot button) or "Botingiz ishlamayapti…", through the
    /// platform bot, at most once per <see cref="HintInterval"/> per cook (claimed on <c>cook_bots.cook_start_hint_at</c>,
    /// so two senders at once give one hint). Nothing for a cook with no bot yet.
    /// </summary>
    public async Task HintAsync(CookChat chat, CookHint hint, CancellationToken cancellationToken)
    {
        if (chat.BotId is not long botId || chat.Username is not { } username)
        {
            return;
        }

        var now = time.GetUtcNow();
        var since = now - HintInterval;
        var claimed = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
            .Where(bot => bot.BotId == botId && (bot.CookStartHintAt == null || bot.CookStartHintAt <= since))
            .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.CookStartHintAt, now), cancellationToken);
        if (claimed == 0)
        {
            return;
        }

        if (hint == CookHint.Start)
        {
            var text = await texts.GetAsync("cook.hint.start", chat.Language, chat.CookId, cancellationToken, ("username", username));
            var button = await texts.GetAsync("cook.hint.button", chat.Language, chat.CookId, cancellationToken);
            outbox.Send(platform.Id, chat.TelegramUserId, text, new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl(button, StartLink(username))));
        }
        else
        {
            var text = await texts.GetAsync(
                "cook.hint.broken",
                chat.Language,
                chat.CookId,
                cancellationToken,
                ("username", username),
                ("support", await support.GetAsync(cancellationToken)));
            outbox.Send(platform.Id, chat.TelegramUserId, text);
        }
    }

    /// <summary>The link that opens the cook's bot with <c>/start cook</c>.</summary>
    public static string StartLink(string username) => $"https://t.me/{username}?start={StartPayload}";
}

/// <summary>Which hint the platform bot adds to a cook message it carries instead of the cook's bot.</summary>
public enum CookHint
{
    /// <summary>The bot works, but may not write to the cook yet: open it and press Start.</summary>
    Start,

    /// <summary>The bot does not work (its token was revoked, or Telegram refused it).</summary>
    Broken,
}

/// <summary>The cook's owner, in their language, and the cook's bot, if any.</summary>
public sealed record CookChat(
    long CookId,
    long TelegramUserId,
    Language Language,
    string CookName,
    long? BotId,
    string? Username,
    CookBotStatus? Status,
    bool Access)
{
    /// <summary>The cook's own bot may write to the cook: cook messages go from it.</summary>
    public bool Direct => BotId is not null && Status == CookBotStatus.Active && Access;
}
