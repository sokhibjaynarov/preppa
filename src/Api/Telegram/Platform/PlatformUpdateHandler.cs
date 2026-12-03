using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram.Bots;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramUser = Telegram.Bot.Types.User;

namespace Oshpazim.Api.Telegram.Platform;

/// <summary>
/// Updates of the platform bot (SPEC "Buyruqlar"): <c>/start</c> with <c>c_</c> (cook invite), <c>i_</c> (admin
/// invite) or <c>src_</c> (where the cook came from), <c>/help</c>, the "register" and "bind" buttons, and
/// <c>managed_bot</c>. Owner commands (<c>/stats</c> …) come in step 8.
/// </summary>
public sealed partial class PlatformUpdateHandler(
    OshpazimDbContext db,
    CookRegistration registration,
    ManagedBotHandler managedBots,
    PlatformAlerts alerts,
    BotTexts texts,
    BotGateway gateway,
    PlatformBot platform,
    ILogger<PlatformUpdateHandler> logger)
{
    public const string RegisterCallbackPrefix = "reg:";

    [GeneratedRegex("^[a-z0-9_]{1,32}$")]
    private static partial Regex SourcePattern();

    public async Task HandleAsync(Update update, CancellationToken cancellationToken)
    {
        switch (update)
        {
            case { ManagedBot: { } managed }:
                await managedBots.HandleAsync(managed, cancellationToken);
                break;

            case { Message: { Text: { } text, From: { IsBot: false } from, Chat.Type: ChatType.Private } }:
                await HandleCommandAsync(from, text, cancellationToken);
                break;

            case { CallbackQuery: { Data: { } data, From: { IsBot: false } from } query }:
                await AnswerAsync(query.Id, cancellationToken);
                await HandleCallbackAsync(from, data, cancellationToken);
                break;

            default:
                logger.LogDebug(
                    "Platform bot update {UpdateId} ignored: kind {Kind} is not handled.", update.Id, update.Type);
                break;
        }
    }

    private async Task HandleCommandAsync(TelegramUser from, string text, CancellationToken cancellationToken)
    {
        var (command, payload) = ParseCommand(text);
        var language = BotTexts.LanguageOf(from.LanguageCode);
        switch (command)
        {
            case "/start" when payload.StartsWith("c_", StringComparison.Ordinal):
                var result = await registration.RegisterAsync(from, source: null, payload[2..], cancellationToken);
                if (result.Outcome == RegistrationOutcome.InvalidInvite)
                {
                    await alerts.SendAsync(from.Id, language, "platform.invite_invalid", null, null, cancellationToken);
                    return;
                }

                await SendCookStatusAsync(from, result, cancellationToken);
                return;

            case "/start" when payload.StartsWith("i_", StringComparison.Ordinal):
                var outcome = await registration.AcceptAdminInviteAsync(from, payload[2..], cancellationToken);
                await alerts.SendAsync(
                    from.Id,
                    language,
                    outcome == AdminInviteOutcome.InvalidInvite ? "platform.invite_invalid" : "platform.admin_added",
                    null,
                    null,
                    cancellationToken);
                return;

            case "/start":
                var source = payload.StartsWith("src_", StringComparison.Ordinal) ? Source(payload[4..]) : null;
                var cookId = await OwnCookAsync(from.Id, cancellationToken);
                if (cookId is long existing)
                {
                    await SendCookStatusAsync(from, new RegistrationResult(RegistrationOutcome.Existing, existing), cancellationToken);
                    return;
                }

                await alerts.SendAsync(
                    from.Id,
                    language,
                    "platform.welcome",
                    async (lang, ct) => new InlineKeyboardMarkup(InlineKeyboardButton.WithCallbackData(
                        await texts.GetAsync("platform.register_button", lang, null, ct),
                        RegisterCallbackPrefix + source)),
                    null,
                    cancellationToken);
                return;

            case "/help":
                await alerts.SendAsync(from.Id, language, "platform.help", null, null, cancellationToken);
                return;

            default:
                logger.LogDebug("Platform bot message from {TelegramId} ignored: not a command.", from.Id);
                return;
        }
    }

    private async Task HandleCallbackAsync(TelegramUser from, string data, CancellationToken cancellationToken)
    {
        if (data.StartsWith(RegisterCallbackPrefix, StringComparison.Ordinal))
        {
            var source = Source(data[RegisterCallbackPrefix.Length..]);
            var result = await registration.RegisterAsync(from, source, cookInviteToken: null, cancellationToken);
            await SendCookStatusAsync(from, result, cancellationToken);
        }
        else if (data.StartsWith(ManagedBotHandler.BindCallbackPrefix, StringComparison.Ordinal))
        {
            await managedBots.BindAsync(from, data, cancellationToken);
        }
    }

    /// <summary>
    /// After registration (or <c>/start</c> by a cook): "your bot is ready" with an add-to-group button, or the
    /// "create my bot" button. A new cook is also announced to the owners, with the same button.
    /// </summary>
    private async Task SendCookStatusAsync(TelegramUser from, RegistrationResult result, CancellationToken cancellationToken)
    {
        var cookBots = db.CookBots.IgnoreQueryFilters([TenantFilter.Name]);
        var cook = await db.Cooks
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(candidate => candidate.Id == result.CookId)
            .Select(candidate => new
            {
                candidate.Id,
                candidate.DisplayName,
                candidate.RequestedBotUsername,
                candidate.Source,
                candidate.TrialEndsAt,
                candidate.CreatedAt,
                BotUsername = cookBots
                    .Where(bot => bot.CookId == candidate.Id)
                    .Select(bot => bot.Username)
                    .FirstOrDefault(),
            })
            .SingleAsync(cancellationToken);
        var language = await LanguageAsync(from, cancellationToken);

        if (cook.BotUsername is { } botUsername)
        {
            await alerts.SendAsync(
                from.Id,
                language,
                "platform.bot_ready",
                async (lang, ct) => new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl(
                    await texts.GetAsync("platform.add_to_group_button", lang, cook.Id, ct),
                    ManagedBotHandler.AddToGroupLink(botUsername))),
                cook.Id,
                cancellationToken,
                ("username", botUsername));
            return;
        }

        var newBotLink = BotUsernames.NewBotLink(
            await platform.GetUsernameAsync(cancellationToken),
            cook.RequestedBotUsername ?? BotUsernames.Suggest(cook.DisplayName, cook.Id),
            cook.DisplayName);
        MarkupFactory createBotButton = async (lang, ct) => new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl(
            await texts.GetAsync("platform.create_bot_button", lang, null, ct), newBotLink));

        if (result.Outcome != RegistrationOutcome.Created)
        {
            await alerts.SendAsync(from.Id, language, "platform.bot_pending", createBotButton, cook.Id, cancellationToken);
            return;
        }

        var trialDays = cook.TrialEndsAt is { } ends ? (int)Math.Round((ends - cook.CreatedAt).TotalDays) : CookRegistration.DefaultTrialDays;
        await alerts.SendAsync(
            from.Id,
            language,
            "platform.registered",
            createBotButton,
            cook.Id,
            cancellationToken,
            ("name", cook.DisplayName),
            ("trial_days", trialDays.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        await alerts.NotifyOwnersAsync(
            "owner.new_cook",
            createBotButton,
            cancellationToken,
            ("name", cook.DisplayName),
            ("source", cook.Source ?? "—"));
    }

    private Task<long?> OwnCookAsync(long telegramUserId, CancellationToken cancellationToken) =>
        (from user in db.Users.IgnoreQueryFilters([TenantFilter.Name])
         join cook in db.Cooks.IgnoreQueryFilters([TenantFilter.Name]) on user.Id equals cook.OwnerUserId
         where user.TelegramUserId == telegramUserId
         orderby cook.Id
         select (long?)cook.Id).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The user's saved language, or Telegram's for someone not in <c>users</c> yet.</summary>
    private async Task<Language> LanguageAsync(TelegramUser from, CancellationToken cancellationToken) =>
        await db.Users.IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.TelegramUserId == from.Id)
            .Select(user => (Language?)user.Language)
            .SingleOrDefaultAsync(cancellationToken)
        ?? BotTexts.LanguageOf(from.LanguageCode);

    private async Task AnswerAsync(string callbackQueryId, CancellationToken cancellationToken)
    {
        try
        {
            await gateway.CallAsync(
                platform.Target, null, "answerCallbackQuery", (client, ct) => client.AnswerCallbackQuery(callbackQueryId, cancellationToken: ct), cancellationToken);
        }
        catch (BotCallFailedException)
        {
            // Only stops the button's spinner; already in bot_errors.
        }
    }

    /// <summary><c>/start payload</c> or <c>/start@bot payload</c> → (<c>/start</c>, <c>payload</c>).</summary>
    internal static (string Command, string Payload) ParseCommand(string text)
    {
        var trimmed = text.Trim();
        var space = trimmed.IndexOf(' ', StringComparison.Ordinal);
        var command = space < 0 ? trimmed : trimmed[..space];
        var payload = space < 0 ? "" : trimmed[(space + 1)..].Trim();
        var at = command.IndexOf('@', StringComparison.Ordinal);
        return ((at < 0 ? command : command[..at]).ToLowerInvariant(), payload);
    }

    private static string? Source(string value)
    {
        var lower = value.ToLowerInvariant();
        return SourcePattern().IsMatch(lower) ? lower : null;
    }
}
