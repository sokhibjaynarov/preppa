using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Telegram.Outbox;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram.Bots;
using Telegram.Bot.Types.ReplyMarkups;

namespace Oshpazim.Api.Telegram.Platform;

/// <summary>Builds a message's buttons in the recipient's language (or returns null for none).</summary>
public delegate Task<ReplyMarkup?> MarkupFactory(Language language, CancellationToken cancellationToken);

/// <summary>
/// Messages the platform bot sends to the owners (SPEC "Darhol yuboriladigan ogohlantirishlar") and to a cook's
/// owner, each in the recipient's language. Queued in the caller's transaction (<see cref="BotOutbox"/>), so an alert
/// is sent exactly when its change commits, and retried until Telegram takes it.
/// </summary>
public sealed class PlatformAlerts(OshpazimDbContext db, BotTexts texts, BotOutbox outbox, PlatformBot platform)
{
    public async Task NotifyOwnersAsync(
        string key,
        MarkupFactory? markup,
        CancellationToken cancellationToken,
        params (string Name, string Value)[] values)
    {
        // admin_users and users carry no tenant here: platform code, joined on the id.
        var owners = await (
                from admin in db.AdminUsers
                join user in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on admin.UserId equals user.Id
                where admin.Role == AdminRole.Owner && user.TelegramUserId != null && user.DeletedAt == null
                select new { TelegramUserId = user.TelegramUserId!.Value, user.Language })
            .ToListAsync(cancellationToken);

        foreach (var owner in owners)
        {
            await SendAsync(owner.TelegramUserId, owner.Language, key, markup, cookId: null, cancellationToken, values);
        }
    }

    public async Task NotifyCookAsync(
        long cookId,
        string key,
        MarkupFactory? markup,
        CancellationToken cancellationToken,
        params (string Name, string Value)[] values)
    {
        var owner = await (
                from cook in db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
                join user in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on cook.OwnerUserId equals user.Id
                where cook.Id == cookId && user.TelegramUserId != null && user.DeletedAt == null
                select new { TelegramUserId = user.TelegramUserId!.Value, user.Language })
            .SingleOrDefaultAsync(cancellationToken);
        if (owner is not null)
        {
            await SendAsync(owner.TelegramUserId, owner.Language, key, markup, cookId, cancellationToken, values);
        }
    }

    /// <summary>
    /// An owner alert about <paramref name="eventKey"/>, unless one was already queued for it: each queued alert row
    /// carries the event (<c>outbox_messages.alert_key</c>, unique per chat). False when the event was reported before.
    /// </summary>
    public Task<bool> NotifyOwnersOnceAsync(
        string eventKey, string key, CancellationToken cancellationToken, params (string Name, string Value)[] values) =>
        NotifyOwnersOnceAsync(eventKey, key, _ => values, cancellationToken);

    /// <summary>
    /// <see cref="NotifyOwnersOnceAsync(string, string, CancellationToken, (string Name, string Value)[])"/> with values that
    /// depend on each owner's language (an amount: "72 000" or "72,000", <c>DeadlineSummary.Format</c>).
    /// </summary>
    public async Task<bool> NotifyOwnersOnceAsync(
        string eventKey, string key, Func<Language, (string Name, string Value)[]> values, CancellationToken cancellationToken)
    {
        if (await db.OutboxMessages.AnyAsync(message => message.AlertKey == eventKey, cancellationToken))
        {
            return false;
        }

        var owners = await (
                from admin in db.AdminUsers
                join user in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on admin.UserId equals user.Id
                where admin.Role == AdminRole.Owner && user.TelegramUserId != null && user.DeletedAt == null
                select new { TelegramUserId = user.TelegramUserId!.Value, user.Language })
            .ToListAsync(cancellationToken);
        foreach (var owner in owners)
        {
            var text = await texts.GetAsync(key, owner.Language, null, cancellationToken, values(owner.Language));
            outbox.Send(platform.Id, owner.TelegramUserId, text, alertKey: eventKey);
        }

        return true;
    }

    /// <summary>The cook's owner as a platform bot chat (Telegram id and language), or null.</summary>
    public async Task<CookRecipient?> CookOwnerAsync(long cookId, CancellationToken cancellationToken) =>
        await (
                from cook in db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
                join user in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on cook.OwnerUserId equals user.Id
                where cook.Id == cookId && user.TelegramUserId != null && user.DeletedAt == null
                select new CookRecipient(user.TelegramUserId!.Value, user.Language, cook.DisplayName))
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>A text already rendered in the recipient's language, through the platform bot.</summary>
    public void SendText(long telegramUserId, string text, ReplyMarkup? markup = null, OutboxFailureAlert? failureAlert = null) =>
        outbox.Send(platform.Id, telegramUserId, text, markup, failureAlert);

    /// <summary>A rendered text under an event key (<c>outbox_messages.alert_key</c>, unique per chat): sent once per key.</summary>
    public void SendKeyed(long telegramUserId, string text, string alertKey, OutboxFailureAlert? failureAlert = null) =>
        outbox.Send(platform.Id, telegramUserId, text, failureAlert: failureAlert, alertKey: alertKey);

    public async Task SendAsync(
        long telegramUserId,
        Language language,
        string key,
        MarkupFactory? markup,
        long? cookId,
        CancellationToken cancellationToken,
        params (string Name, string Value)[] values)
    {
        var text = await texts.GetAsync(key, language, cookId, cancellationToken, values);
        var buttons = markup is null ? null : await markup(language, cancellationToken);
        outbox.Send(platform.Id, telegramUserId, text, buttons);
    }
}

/// <summary>A cook's owner as the platform bot reaches them.</summary>
public sealed record CookRecipient(long TelegramUserId, Language Language, string CookName);
