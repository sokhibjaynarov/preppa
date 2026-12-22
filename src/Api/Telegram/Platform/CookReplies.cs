using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramUser = Telegram.Bot.Types.User;

namespace Preppa.Api.Telegram.Platform;

/// <summary>What the platform bot says to a cook: where their own bot stands, and their <c>/today</c> and <c>/summary</c>.</summary>
public sealed class CookReplies(
    PreppaDbContext db,
    CookRegistration registration,
    CreateBotButton createBot,
    OpenCookButton openCook,
    GroupLinks groupLinks,
    PlatformAlerts alerts,
    Deadlines.CookNotifications cookNotifications,
    CookMessenger cookMessenger,
    BotTexts texts)
{
    /// <summary>
    /// After registration (or <c>/start</c> by a cook): "your bot is ready" with the group link, or the "create my bot"
    /// link with a fresh pending request, for the cook only (spec §13a.4: a bot an owner creates stays in the owner's
    /// Telegram account). A new cook is announced to the owners with a link to its admin page.
    /// </summary>
    public async Task SendCookStatusAsync(TelegramUser from, long cookId, bool created, CancellationToken cancellationToken)
    {
        var cookBots = db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).Linked();
        var cook = await db.Cooks
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(candidate => candidate.Id == cookId)
            .Select(candidate => new
            {
                candidate.Id,
                candidate.DisplayName,
                candidate.Source,
                candidate.TrialEndsAt,
                candidate.CreatedAt,
                BotUsername = cookBots.Where(bot => bot.CookId == candidate.Id).Select(bot => bot.Username).FirstOrDefault(),
            })
            .SingleAsync(cancellationToken);
        var language = await PlatformUsers.LanguageAsync(db, from, cancellationToken);

        if (cook.BotUsername is { } botUsername)
        {
            var groupLink = GroupLinks.Link(botUsername, await groupLinks.ActiveTokenAsync(cook.Id, cancellationToken));
            await alerts.SendAsync(
                from.Id,
                language,
                "platform.bot_ready",
                async (lang, ct) => new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl(
                    await texts.GetAsync("platform.add_to_group_button", lang, cook.Id, ct), groupLink)),
                cook.Id,
                cancellationToken,
                ("username", botUsername));
            return;
        }

        var createBotButton = await createBot.ForAsync(from.Id, cook.Id, cook.DisplayName, cancellationToken);

        if (!created)
        {
            await alerts.SendAsync(from.Id, language, "platform.bot_pending", createBotButton, cook.Id, cancellationToken);
            return;
        }

        var trialDays = cook.TrialEndsAt is { } ends ? (int)Math.Round((ends - cook.CreatedAt).TotalDays) : Preppa.Api.Admin.PlatformSettings.DefaultTrialDays;
        await alerts.SendAsync(
            from.Id,
            language,
            "platform.registered",
            createBotButton,
            cook.Id,
            cancellationToken,
            ("name", cook.DisplayName),
            ("trial_days", trialDays.ToString(CultureInfo.InvariantCulture)));
        await alerts.NotifyOwnersAsync(
            "owner.new_cook",
            openCook.For(cook.Id),
            cancellationToken,
            ("name", cook.DisplayName),
            ("source", cook.Source ?? "—"));
    }

    /// <summary><c>/today</c> or <c>/summary</c>; false when the person is not a cook, so nothing was said.</summary>
    public async Task<bool> TryAnswerAsync(TelegramUser from, string command, CancellationToken cancellationToken)
    {
        if (await registration.OwnCookOfAsync(from.Id, cancellationToken) is long ownCookId
            && await cookMessenger.ChatAsync(ownCookId, cancellationToken) is { } owner)
        {
            if (owner.Direct)
            {
                // The cook's own bot works and may write to them: that is where these live now.
                await alerts.SendAsync(
                    from.Id,
                    owner.Language,
                    "platform.today_moved",
                    async (lang, ct) => new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl(
                        await texts.GetAsync("cook.hint.button", lang, ownCookId, ct), CookMessenger.StartLink(owner.Username!))),
                    ownCookId,
                    cancellationToken,
                    ("username", owner.Username!),
                    ("command", command));
                return true;
            }

            // Fallback: the cook's bot cannot reach them yet, so the platform bot answers (with the daily hint).
            await (command == "/today"
                ? cookNotifications.TodayAsync(ownCookId, owner, cancellationToken)
                : cookNotifications.CurrentSummaryAsync(ownCookId, owner, cancellationToken));
            return true;
        }

        return false;
    }
}
