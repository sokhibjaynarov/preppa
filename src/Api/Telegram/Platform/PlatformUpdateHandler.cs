using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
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
/// Updates of the platform bot (SPEC "Buyruqlar", "Oshpaz paneli" 1): <c>/start</c> with <c>c_</c> (cook invite),
/// <c>i_</c> (admin invite), <c>h_</c> (handover of an admin-made cook, its phone step and acceptance) or <c>src_</c>
/// (where the cook came from), "Men oshpazman", the registration steps (name,
/// phone contact, district, photo), <c>/help</c>, <c>managed_bot</c>, and the cook's <c>/today</c> and <c>/summary</c>
/// (step 7: everything for the cook comes from the platform bot), and the owner mode's <c>/stats</c>, <c>/cook</c>,
/// <c>/errors</c>, <c>/trials</c> for admins (step 8, <see cref="Owner.OwnerBot"/>), and <c>/language</c> with its
/// <c>lang:</c> buttons (<see cref="BotLanguage"/>). Every text goes in the user's saved language, Telegram's only for
/// someone not in <c>users</c> yet.
/// Every reply goes through the outbox, in the webhook's transaction.
/// </summary>
public sealed partial class PlatformUpdateHandler(
    OshpazimDbContext db,
    CookRegistration registration,
    BotCreationRequests creationRequests,
    GroupLinks groupLinks,
    ManagedBotHandler managedBots,
    PlatformAlerts alerts,
    Deadlines.CookNotifications cookNotifications,
    CookMessenger cookMessenger,
    Owner.OwnerBot ownerBot,
    BotTexts texts,
    BotLanguage botLanguage,
    SupportContact support,
    BotGateway gateway,
    PlatformBot platform,
    IOptions<Owner.AdminPanelOptions> panel,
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

            case { Message: { From: { IsBot: false } from, Chat.Type: ChatType.Private } message }:
                await HandleMessageAsync(from, message, cancellationToken);
                break;

            case { CallbackQuery: { Data: { } data, From: { IsBot: false } from } query }:
                await AnswerAsync(query.Id, cancellationToken);
                if (BotLanguage.TryParse(data, out var picked, out var pickedSource))
                {
                    await PickLanguageAsync(from, picked, pickedSource is null ? null : Source(pickedSource), cancellationToken);
                }
                else if (data.StartsWith(RegisterCallbackPrefix, StringComparison.Ordinal))
                {
                    var result = await registration.StartAsync(from, Source(data[RegisterCallbackPrefix.Length..]), null, cancellationToken);
                    await ReplyAsync(from, result, cancellationToken);
                }

                break;

            default:
                logger.LogDebug(
                    "Platform bot update {UpdateId} ignored: kind {Kind} is not handled.", update.Id, update.Type);
                break;
        }
    }

    private async Task HandleMessageAsync(TelegramUser from, Message message, CancellationToken cancellationToken)
    {
        if (message.Contact is not null)
        {
            await ReplyIfRegisteringAsync(from, await registration.ContactAsync(message, cancellationToken), cancellationToken);
            return;
        }

        if (message.Photo is [_, ..] sizes)
        {
            var largest = sizes.MaxBy(size => (long)size.Width * size.Height)!;
            await ReplyIfRegisteringAsync(from, await registration.PhotoAsync(from, largest.FileId, cancellationToken), cancellationToken);
            return;
        }

        if (message.Text is not { } text)
        {
            await ReplyIfRegisteringAsync(from, await registration.CurrentAsync(from, cancellationToken), cancellationToken);
            return;
        }

        var (command, payload) = ParseCommand(text);
        var language = await LanguageAsync(from, cancellationToken);
        switch (command)
        {
            case "/start" when payload.StartsWith("c_", StringComparison.Ordinal):
                await ReplyAsync(from, await registration.StartAsync(from, null, payload[2..], cancellationToken), cancellationToken);
                return;

            case "/start" when payload.StartsWith("h_", StringComparison.Ordinal):
                await ReplyAsync(from, await registration.StartHandoverAsync(from, payload[2..], cancellationToken), cancellationToken);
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
                if (await registration.OwnCookOfAsync(from.Id, cancellationToken) is long cookId)
                {
                    await SendCookStatusAsync(from, cookId, created: false, cancellationToken);
                    return;
                }

                if (await registration.CurrentAsync(from, cancellationToken) is { } current)
                {
                    await ReplyAsync(from, current, cancellationToken);
                    return;
                }

                var source = payload.StartsWith("src_", StringComparison.Ordinal) ? Source(payload[4..]) : null;
                if (!TelegramLanguageCode.IsSpoken(from.LanguageCode) && !await KnownAsync(from, cancellationToken))
                {
                    await alerts.SendAsync(
                        from.Id,
                        language,
                        "platform.language_prompt",
                        async (lang, ct) => new InlineKeyboardMarkup(await botLanguage.ButtonsAsync(lang, null, ct, source)),
                        null,
                        cancellationToken);
                    return;
                }

                await SendWelcomeAsync(from, language, source, cancellationToken);
                return;

            case "/language":
                await alerts.SendAsync(
                    from.Id,
                    language,
                    "platform.language_prompt",
                    async (lang, ct) => new InlineKeyboardMarkup(await botLanguage.ButtonsAsync(lang, null, ct)),
                    null,
                    cancellationToken);
                return;

            case "/today" or "/summary":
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
                        return;
                    }

                    // Fallback: the cook's bot cannot reach them yet, so the platform bot answers (with the daily hint).
                    await (command == "/today"
                        ? cookNotifications.TodayAsync(ownCookId, owner, cancellationToken)
                        : cookNotifications.CurrentSummaryAsync(ownCookId, owner, cancellationToken));
                    return;
                }

                await ReplyIfRegisteringAsync(from, await registration.TextAsync(from, text, cancellationToken), cancellationToken);
                return;

            case "/stats" or "/cook" or "/errors" or "/trials":
                // Owner mode: only for admin_users; anyone else's text goes where any other text goes.
                if (await ownerBot.AdminAsync(from.Id, cancellationToken) is { } admin)
                {
                    var reply = command switch
                    {
                        "/stats" => await ownerBot.StatsAsync(admin, cancellationToken),
                        "/cook" => await ownerBot.CookAsync(admin, payload, cancellationToken),
                        "/errors" => await ownerBot.ErrorsAsync(admin, cancellationToken),
                        _ => await ownerBot.TrialsAsync(admin, cancellationToken),
                    };
                    foreach (var part in Deadlines.DeadlineSummary.Split(reply))
                    {
                        alerts.SendText(from.Id, part);
                    }

                    return;
                }

                await ReplyIfRegisteringAsync(from, await registration.TextAsync(from, text, cancellationToken), cancellationToken);
                return;

            case "/help":
                await alerts.SendAsync(
                    from.Id, language, "platform.help", null, null, cancellationToken, ("support", await support.GetAsync(cancellationToken)));
                return;

            default:
                await ReplyIfRegisteringAsync(from, await registration.TextAsync(from, text, cancellationToken), cancellationToken);
                return;
        }
    }

    /// <summary>"Men oshpazman", in the person's language (asked first on <c>/start</c> when Telegram's is neither Uzbek nor Russian).</summary>
    private Task SendWelcomeAsync(TelegramUser from, Language language, string? source, CancellationToken cancellationToken) =>
        alerts.SendAsync(
            from.Id,
            language,
            "platform.welcome",
            async (lang, ct) => new InlineKeyboardMarkup(InlineKeyboardButton.WithCallbackData(
                await texts.GetAsync("platform.register_button", lang, null, ct), RegisterCallbackPrefix + source)),
            null,
            cancellationToken);

    /// <summary>
    /// Saves the pick and confirms it in the new language, then carries on where the person was: a registration repeats
    /// its question, someone with nothing going on (not a cook, not an admin) gets the welcome again.
    /// </summary>
    private async Task PickLanguageAsync(TelegramUser from, Language language, string? source, CancellationToken cancellationToken)
    {
        await botLanguage.SaveAsync(from, language, cancellationToken);
        await alerts.SendAsync(from.Id, language, "platform.language_saved", null, null, cancellationToken);

        if (await registration.OwnCookOfAsync(from.Id, cancellationToken) is not null)
        {
            return;
        }

        if (await registration.CurrentAsync(from, cancellationToken) is { } current)
        {
            await ReplyAsync(from, current, cancellationToken);
            return;
        }

        if (await ownerBot.AdminAsync(from.Id, cancellationToken) is null)
        {
            await SendWelcomeAsync(from, language, source, cancellationToken);
        }
    }

    private async Task ReplyIfRegisteringAsync(TelegramUser from, RegistrationResult? result, CancellationToken cancellationToken)
    {
        if (result is null)
        {
            logger.LogDebug("Platform bot message from {TelegramId} ignored: no registration in progress.", from.Id);
            return;
        }

        await ReplyAsync(from, result, cancellationToken);
    }

    private async Task ReplyAsync(TelegramUser from, RegistrationResult result, CancellationToken cancellationToken)
    {
        var language = await LanguageAsync(from, cancellationToken);
        switch (result.State)
        {
            case RegistrationState.Created or RegistrationState.Existing:
                await SendCookStatusAsync(from, result.CookId!.Value, result.State == RegistrationState.Created, cancellationToken);
                return;

            case RegistrationState.HandoverWelcome:
                var cookName = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
                    .Where(cook => cook.Id == result.CookId).Select(cook => cook.DisplayName).SingleAsync(cancellationToken);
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
                    result.CookId,
                    cancellationToken,
                    ("name", cookName));
                return;

            case RegistrationState.HandedOver:
                await SendHandedOverAsync(from, result.CookId!.Value, result.TrialDays, cancellationToken);
                return;

            case RegistrationState.HandoverInvalid:
                await SendPlainAsync(from, language, "platform.handover_invalid", cancellationToken);
                return;

            case RegistrationState.HandoverHasCook:
                await SendPlainAsync(from, language, "platform.handover_has_cook", cancellationToken);
                return;

            case RegistrationState.HandoverPhoneMismatch:
                await SendPlainAsync(from, language, "platform.handover_phone_mismatch", cancellationToken);
                return;

            case RegistrationState.AskPhone or RegistrationState.PhoneInvalid:
                await alerts.SendAsync(
                    from.Id,
                    language,
                    result.State == RegistrationState.AskPhone ? "platform.ask_phone" : "platform.phone_invalid",
                    async (lang, ct) => new ReplyKeyboardMarkup(KeyboardButton.WithRequestContact(
                        await texts.GetAsync("platform.phone_button", lang, null, ct)))
                    {
                        ResizeKeyboard = true,
                        OneTimeKeyboard = true,
                    },
                    null,
                    cancellationToken);
                return;

            case RegistrationState.AskDistrict:
                // The phone is in: the contact keyboard goes away.
                await alerts.SendAsync(
                    from.Id, language, "platform.ask_district", (_, _) => Task.FromResult<ReplyMarkup?>(new ReplyKeyboardRemove()), null, cancellationToken);
                return;

            default:
                var key = result.State switch
                {
                    RegistrationState.AskName => "platform.ask_name",
                    RegistrationState.NameInvalid => "platform.name_invalid",
                    RegistrationState.DistrictInvalid => "platform.district_invalid",
                    RegistrationState.AskPhoto => "platform.ask_photo",
                    RegistrationState.PhotoInvalid => "platform.photo_invalid",
                    _ => "platform.invite_invalid",
                };
                await alerts.SendAsync(from.Id, language, key, null, null, cancellationToken);
                return;
        }
    }

    /// <summary>
    /// After registration (or <c>/start</c> by a cook): "your bot is ready" with the group link, or the "create my bot"
    /// link with a fresh pending request, for the cook only (spec §13a.4: a bot an owner creates stays in the owner's
    /// Telegram account). A new cook is announced to the owners with a link to its admin page.
    /// </summary>
    private async Task SendCookStatusAsync(TelegramUser from, long cookId, bool created, CancellationToken cancellationToken)
    {
        var cookBots = db.CookBots.IgnoreQueryFilters([TenantFilter.Name]);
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
        var language = await LanguageAsync(from, cancellationToken);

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

        var createBotButton = await CreateBotButtonAsync(from, cook.Id, cook.DisplayName, cancellationToken);

        if (!created)
        {
            await alerts.SendAsync(from.Id, language, "platform.bot_pending", createBotButton, cook.Id, cancellationToken);
            return;
        }

        var trialDays = cook.TrialEndsAt is { } ends ? (int)Math.Round((ends - cook.CreatedAt).TotalDays) : Oshpazim.Api.Admin.PlatformSettings.DefaultTrialDays;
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
            OpenCookButton(cook.Id),
            cancellationToken,
            ("name", cook.DisplayName),
            ("source", cook.Source ?? "—"));
    }

    /// <summary>A fresh "Botimni yaratish" request for the person only, and the button that opens Telegram's bot creation.</summary>
    private async Task<MarkupFactory> CreateBotButtonAsync(TelegramUser from, long cookId, string displayName, CancellationToken cancellationToken)
    {
        var suggested = creationRequests.Issue(cookId, displayName, [from.Id]);
        var newBotLink = BotUsernames.NewBotLink(await platform.GetUsernameAsync(cancellationToken), suggested, displayName);
        return async (lang, ct) => new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl(
            await texts.GetAsync("platform.create_bot_button", lang, null, ct), newBotLink));
    }

    /// <summary>"Oshpazni ochish": the cook's admin page, when <c>Admin:PanelUrl</c> is set; otherwise no button.</summary>
    private MarkupFactory? OpenCookButton(long cookId)
    {
        if (panel.Value.PanelUrl is not { Length: > 0 } url)
        {
            return null;
        }

        var link = $"{url.TrimEnd('/')}/cooks/{cookId.ToString(CultureInfo.InvariantCulture)}";
        return async (lang, ct) => new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl(
            await texts.GetAsync("owner.open_cook_button", lang, null, ct), link));
    }

    /// <summary>
    /// The person took the cook (spec §2 "Oshpaz" 2, designs 05 and 08). A cook without a bot: "Tabriklaymiz… Botimni
    /// yaratish" to them, with the trial days when the trial started now (<paramref name="trialDays"/>; null for a cook
    /// released from an earlier owner, whose trial stays). A cook with a bot (released, PR3): its username and an
    /// "open the bot" button, since the bot writes to them only after they press Start there. The owners get the notice,
    /// never a create-bot button.
    /// </summary>
    private async Task SendHandedOverAsync(TelegramUser from, long cookId, int? trialDays, CancellationToken cancellationToken)
    {
        var displayName = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => cook.Id == cookId).Select(cook => cook.DisplayName).SingleAsync(cancellationToken);
        var botUsername = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
            .Where(bot => bot.CookId == cookId).Select(bot => bot.Username).SingleOrDefaultAsync(cancellationToken);
        var language = await LanguageAsync(from, cancellationToken);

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
                await CreateBotButtonAsync(from, cookId, displayName, cancellationToken),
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
                await CreateBotButtonAsync(from, cookId, displayName, cancellationToken),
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
                "owner.cook_handover_accepted_with_bot", OpenCookButton(cookId), cancellationToken,
                ("cook", displayName), ("owner", owner), ("bot", "@" + ownBot));
        }
        else
        {
            await alerts.NotifyOwnersAsync(
                "owner.cook_handover_accepted", OpenCookButton(cookId), cancellationToken, ("cook", displayName), ("owner", owner));
        }
    }

    private Task SendPlainAsync(TelegramUser from, Language language, string key, CancellationToken cancellationToken) =>
        alerts.SendAsync(
            from.Id, language, key, (_, _) => Task.FromResult<ReplyMarkup?>(new ReplyKeyboardRemove()), null, cancellationToken);

    /// <summary>Someone with a <c>users</c> row: their language is saved (picked, or taken from Telegram on first contact).</summary>
    private Task<bool> KnownAsync(TelegramUser from, CancellationToken cancellationToken) =>
        db.Users.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(user => user.TelegramUserId == from.Id, cancellationToken);

    /// <summary>The user's saved language, or Telegram's for someone not in <c>users</c> yet.</summary>
    private async Task<Language> LanguageAsync(TelegramUser from, CancellationToken cancellationToken) =>
        await db.Users.IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.TelegramUserId == from.Id)
            .Select(user => (Language?)user.Language)
            .SingleOrDefaultAsync(cancellationToken)
        ?? BotTexts.LanguageOf(from.LanguageCode);

    /// <summary>Stops the button's spinner. Not part of the update's outcome, so it is sent directly, best effort.</summary>
    private async Task AnswerAsync(string callbackQueryId, CancellationToken cancellationToken)
    {
        try
        {
            await gateway.CallAsync(
                platform.Target, null, "answerCallbackQuery", (client, ct) => client.AnswerCallbackQuery(callbackQueryId, cancellationToken: ct), cancellationToken);
        }
        catch (BotCallFailedException)
        {
            // Already in bot_errors.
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
