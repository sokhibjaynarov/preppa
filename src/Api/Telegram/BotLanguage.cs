using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Telegram.Auth;
using Oshpazim.Infrastructure.Users;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramUser = Telegram.Bot.Types.User;

namespace Oshpazim.Api.Telegram;

/// <summary>
/// The language picker of both bots (SPEC "Telegram bot" → "Til"): <c>/language</c> and, on the platform bot's
/// <c>/start</c> before the welcome, for someone new whose Telegram language is neither Uzbek nor Russian, three buttons
/// <c>lang:uz</c> / <c>lang:ru</c> / <c>lang:en</c> (English only when picked: step 18). A pick is saved in
/// <c>users.language</c> (the row is created for someone not seen yet): every bot text and the Mini App read it.
/// </summary>
public sealed class BotLanguage(BotTexts texts, TelegramUserStore users)
{
    public const string CallbackPrefix = "lang:";

    /// <summary>
    /// <c>lang:uz</c>, <c>lang:ru</c> or <c>lang:en</c>, optionally followed by <c>:&lt;source&gt;</c> (the <c>/start</c> question keeps where the
    /// person came from, <c>src_</c>, for the welcome the pick brings). Any other value picks nothing.
    /// </summary>
    public static bool TryParse(string data, out Language language, out string? source)
    {
        language = default;
        source = null;
        if (!data.StartsWith(CallbackPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var rest = data[CallbackPrefix.Length..];
        var colon = rest.IndexOf(':', StringComparison.Ordinal);
        var code = colon < 0 ? rest : rest[..colon];
        source = colon < 0 || colon == rest.Length - 1 ? null : rest[(colon + 1)..];
        switch (code)
        {
            case "uz":
                language = Language.Uz;
                return true;
            case "ru":
                language = Language.Ru;
                return true;
            case "en":
                language = Language.En;
                return true;
            default:
                source = null;
                return false;
        }
    }

    /// <summary>
    /// One row of three buttons, each named in its own language (<c>language.button_uz</c>, <c>language.button_ru</c>,
    /// <c>language.button_en</c>).
    /// <paramref name="source"/> must already be a valid source (<c>[a-z0-9_]{1,32}</c>): callback data stays under 64 bytes.
    /// </summary>
    public async Task<InlineKeyboardButton[]> ButtonsAsync(Language language, long? cookId, CancellationToken cancellationToken, string? source = null)
    {
        var suffix = source is null ? "" : ":" + source;
        return
        [
            InlineKeyboardButton.WithCallbackData(await texts.GetAsync("language.button_uz", language, cookId, cancellationToken), CallbackPrefix + "uz" + suffix),
            InlineKeyboardButton.WithCallbackData(await texts.GetAsync("language.button_ru", language, cookId, cancellationToken), CallbackPrefix + "ru" + suffix),
            InlineKeyboardButton.WithCallbackData(await texts.GetAsync("language.button_en", language, cookId, cancellationToken), CallbackPrefix + "en" + suffix),
        ];
    }

    public Task<long> SaveAsync(TelegramUser from, Language language, CancellationToken cancellationToken) =>
        users.SetLanguageAsync(
            new TelegramWebAppUser(from.Id, from.FirstName, from.LastName, from.Username, from.LanguageCode), language, cancellationToken);
}
