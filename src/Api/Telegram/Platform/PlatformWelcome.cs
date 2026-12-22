using System.Text.RegularExpressions;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramUser = Telegram.Bot.Types.User;

namespace Preppa.Api.Telegram.Platform;

/// <summary>
/// How the platform bot receives a person: <c>/start</c> without an invite, the language question
/// (<see cref="BotLanguage"/>) with what follows a pick, and the welcome with its "Men oshpazman" button.
/// </summary>
public sealed partial class PlatformWelcome(
    PreppaDbContext db,
    CookRegistration registration,
    RegistrationReplies replies,
    CookReplies cooks,
    Owner.OwnerBot ownerBot,
    PlatformAlerts alerts,
    BotLanguage botLanguage,
    BotTexts texts)
{
    public const string RegisterCallbackPrefix = "reg:";

    [GeneratedRegex("^[a-z0-9_]{1,32}$")]
    private static partial Regex SourcePattern();

    /// <summary>
    /// <c>/start</c>, plain or with <c>src_</c>: a cook sees where their bot stands, someone registering gets their
    /// question again, anyone else the welcome, after the language question when it has to be asked.
    /// </summary>
    public async Task StartAsync(TelegramUser from, string payload, Language language, CancellationToken cancellationToken)
    {
        if (await registration.OwnCookOfAsync(from.Id, cancellationToken) is long cookId)
        {
            await cooks.SendCookStatusAsync(from, cookId, created: false, cancellationToken);
            return;
        }

        if (await registration.CurrentAsync(from, cancellationToken) is { } current)
        {
            await replies.ReplyAsync(from, current, cancellationToken);
            return;
        }

        var source = payload.StartsWith("src_", StringComparison.Ordinal) ? Source(payload[4..]) : null;
        if (!TelegramLanguageCode.IsSpoken(from.LanguageCode) && !await PlatformUsers.KnownAsync(db, from, cancellationToken))
        {
            await AskLanguageAsync(from, language, source, cancellationToken);
            return;
        }

        await SendWelcomeAsync(from, language, source, cancellationToken);
    }

    /// <summary>
    /// The three language buttons: on <c>/language</c>, and on the <c>/start</c> of someone new, where they keep
    /// <paramref name="source"/> for the welcome the pick brings.
    /// </summary>
    public Task AskLanguageAsync(TelegramUser from, Language language, string? source, CancellationToken cancellationToken) =>
        alerts.SendAsync(
            from.Id,
            language,
            "platform.language_prompt",
            async (lang, ct) => new InlineKeyboardMarkup(await botLanguage.ButtonsAsync(lang, null, ct, source)),
            null,
            cancellationToken);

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
    public async Task PickLanguageAsync(TelegramUser from, Language language, string? source, CancellationToken cancellationToken)
    {
        await botLanguage.SaveAsync(from, language, cancellationToken);
        await alerts.SendAsync(from.Id, language, "platform.language_saved", null, null, cancellationToken);

        if (await registration.OwnCookOfAsync(from.Id, cancellationToken) is not null)
        {
            return;
        }

        if (await registration.CurrentAsync(from, cancellationToken) is { } current)
        {
            await replies.ReplyAsync(from, current, cancellationToken);
            return;
        }

        if (await ownerBot.AdminAsync(from.Id, cancellationToken) is null)
        {
            await SendWelcomeAsync(from, language, source, cancellationToken);
        }
    }

    internal static string? Source(string value)
    {
        var lower = value.ToLowerInvariant();
        return SourcePattern().IsMatch(lower) ? lower : null;
    }
}
