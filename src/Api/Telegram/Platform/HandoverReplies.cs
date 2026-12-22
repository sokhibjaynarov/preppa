using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramUser = Telegram.Bot.Types.User;

namespace Preppa.Api.Telegram.Platform;

/// <summary>
/// What the platform bot says to the person with an <c>h_</c> link (docs/superpowers/specs/2026-12-10-cook-handover.md):
/// the welcome that names the cook, why the link does not work for them, and the end of the handover.
/// </summary>
public sealed class HandoverReplies(
    PreppaDbContext db, CreateBotButton createBot, OpenCookButton openCook, PlatformAlerts alerts, BotTexts texts)
{
    /// <summary>The cook's name and the "send my phone" button.</summary>
    public async Task SendWelcomeAsync(TelegramUser from, Language language, long cookId, CancellationToken cancellationToken)
    {
        var cookName = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => cook.Id == cookId).Select(cook => cook.DisplayName).SingleAsync(cancellationToken);
        await alerts.SendAsync(
            from.Id,
            language,
            "platform.handover_welcome",
            async (lang, ct) => new ReplyKeyboardMarkup(KeyboardButton.WithRequestContact(
                await texts.GetAsync("platform.phone_button", lang, null, ct)))
            {
                ResizeKeyboard = true,
                OneTimeKeyboard = true,
            },
            cookId,
            cancellationToken,
            ("name", cookName));
    }

    /// <summary>
    /// The person took the cook (spec §2 "Oshpaz" 2, designs 05 and 08). A cook without a bot: "Tabriklaymiz… Botimni
    /// yaratish" to them, with the trial days when the trial started now (<paramref name="trialDays"/>; null for a cook
    /// released from an earlier owner, whose trial stays). A cook with a bot (released, PR3): its username and an
    /// "open the bot" button, since the bot writes to them only after they press Start there. The owners get the notice,
    /// never a create-bot button.
    /// </summary>
    public async Task SendHandedOverAsync(TelegramUser from, long cookId, int? trialDays, CancellationToken cancellationToken)
    {
        var displayName = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => cook.Id == cookId).Select(cook => cook.DisplayName).SingleAsync(cancellationToken);
        var botUsername = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).Linked()
            .Where(bot => bot.CookId == cookId).Select(bot => bot.Username).SingleOrDefaultAsync(cancellationToken);
        var language = await PlatformUsers.LanguageAsync(db, from, cancellationToken);

        if (botUsername is { Length: > 0 } bot)
        {
            var botLink = CookMessenger.StartLink(bot);
            await alerts.SendAsync(
                from.Id,
                language,
                "platform.handover_done_with_bot",
                async (lang, ct) => new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl(
                    await texts.GetAsync("platform.open_bot_button", lang, null, ct), botLink)),
                cookId,
                cancellationToken,
                ("name", from.FirstName),
                ("cook", displayName),
                ("bot", "@" + bot));
        }
        else if (trialDays is int days)
        {
            await alerts.SendAsync(
                from.Id,
                language,
                "platform.handover_done",
                await createBot.ForAsync(from.Id, cookId, displayName, cancellationToken),
                cookId,
                cancellationToken,
                ("name", from.FirstName),
                ("cook", displayName),
                ("trial_days", days.ToString(CultureInfo.InvariantCulture)));
        }
        else
        {
            await alerts.SendAsync(
                from.Id,
                language,
                "platform.handover_done_again",
                await createBot.ForAsync(from.Id, cookId, displayName, cancellationToken),
                cookId,
                cancellationToken,
                ("name", from.FirstName),
                ("cook", displayName));
        }

        var person = $"{from.FirstName} {from.LastName}".Trim();
        var owner = from.Username is { Length: > 0 } username ? $"{person} (@{username})" : person;
        if (botUsername is { Length: > 0 } ownBot)
        {
            await alerts.NotifyOwnersAsync(
                "owner.cook_handover_accepted_with_bot", openCook.For(cookId), cancellationToken,
                ("cook", displayName), ("owner", owner), ("bot", "@" + ownBot));
        }
        else
        {
            await alerts.NotifyOwnersAsync(
                "owner.cook_handover_accepted", openCook.For(cookId), cancellationToken, ("cook", displayName), ("owner", owner));
        }
    }

    public Task SendPlainAsync(TelegramUser from, Language language, string key, CancellationToken cancellationToken) =>
        alerts.SendAsync(
            from.Id, language, key, (_, _) => Task.FromResult<ReplyMarkup?>(new ReplyKeyboardRemove()), null, cancellationToken);
}
