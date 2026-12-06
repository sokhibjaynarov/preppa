using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Telegram.Auth;
using Oshpazim.Infrastructure.Users;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramUser = Telegram.Bot.Types.User;

namespace Oshpazim.Api.Telegram;

/// <summary>
/// The language picker of both bots (SPEC "Telegram bot" → "Til"): <c>/language</c> and, on the platform bot's welcome,
/// for a Telegram language other than Uzbek or Russian, two buttons <c>lang:uz</c> / <c>lang:ru</c>. A pick is saved in
/// <c>users.language</c> (the row is created for someone not seen yet): every bot text and the Mini App read it.
/// </summary>
public sealed class BotLanguage(BotTexts texts, TelegramUserStore users)
{
    public const string CallbackPrefix = "lang:";

    /// <summary>
    /// <c>lang:uz</c> or <c>lang:ru</c>, optionally followed by <c>:&lt;source&gt;</c> (the welcome's buttons keep where the
    /// person came from, <c>src_</c>, for the welcome they bring back). Any other value picks nothing.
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
            default:
                source = null;
                return false;
        }
    }

    /// <summary>Telegram's <c>language_code</c> is one the bots speak (<c>uz</c>, <c>ru</c>, with or without a region).</summary>
    public static bool IsSpoken(string? telegramLanguageCode)
    {
        if (string.IsNullOrEmpty(telegramLanguageCode))
        {
            return false;
        }

        var dash = telegramLanguageCode.IndexOf('-', StringComparison.Ordinal);
        var primary = dash < 0 ? telegramLanguageCode : telegramLanguageCode[..dash];
        return primary.Equals("uz", StringComparison.OrdinalIgnoreCase) || primary.Equals("ru", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// One row of two buttons, each named in its own language (<c>language.button_uz</c>, <c>language.button_ru</c>).
    /// <paramref name="source"/> must already be a valid source (<c>[a-z0-9_]{1,32}</c>): callback data stays under 64 bytes.
    /// </summary>
    public async Task<InlineKeyboardButton[]> ButtonsAsync(Language language, long? cookId, CancellationToken cancellationToken, string? source = null)
    {
        var suffix = source is null ? "" : ":" + source;
        return
        [
            InlineKeyboardButton.WithCallbackData(await texts.GetAsync("language.button_uz", language, cookId, cancellationToken), CallbackPrefix + "uz" + suffix),
            InlineKeyboardButton.WithCallbackData(await texts.GetAsync("language.button_ru", language, cookId, cancellationToken), CallbackPrefix + "ru" + suffix),
        ];
    }

    public Task<long> SaveAsync(TelegramUser from, Language language, CancellationToken cancellationToken) =>
        users.SetLanguageAsync(
            new TelegramWebAppUser(from.Id, from.FirstName, from.LastName, from.Username, from.LanguageCode), language, cancellationToken);
}
