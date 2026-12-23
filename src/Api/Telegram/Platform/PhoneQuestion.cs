using Microsoft.Extensions.Options;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Telegram;
using Telegram.Bot.Types.ReplyMarkups;

namespace Preppa.Api.Telegram.Platform;

/// <summary>
/// Where the platform bot asks for a phone, in the registration and in the handover of a cook: the "send my phone"
/// keyboard and, once the landing publishes them (<see cref="TelegramOptions.PrivacyUrl"/>), the links to the privacy policy
/// and to the terms for cooks. The links are lines of the text, because a message has one markup and here it is the keyboard.
/// </summary>
public sealed class PhoneQuestion(BotTexts texts, PlatformAlerts alerts, IOptions<TelegramOptions> options)
{
    /// <param name="key">The text that asks, as each conversation words it.</param>
    public async Task AskAsync(
        long telegramUserId,
        Language language,
        string key,
        long? cookId,
        CancellationToken cancellationToken,
        params (string Name, string Value)[] values)
    {
        var text = await texts.GetAsync(key, language, cookId, cancellationToken, values);
        if (options.Value.PrivacyUrl is { Length: > 0 } privacyUrl)
        {
            text += "\n\n" + await texts.GetAsync(
                "platform.documents",
                language,
                null,
                cancellationToken,
                ("privacy", PageIn(language, privacyUrl, "privacy")),
                ("terms", PageIn(language, privacyUrl, "terms")));
        }

        alerts.SendText(telegramUserId, text, await KeyboardAsync(language, cancellationToken));
    }

    /// <summary>After an answer that is not the person's own contact. The question with the link stands right above it.</summary>
    public Task AskAgainAsync(long telegramUserId, Language language, CancellationToken cancellationToken) =>
        alerts.SendAsync(telegramUserId, language, "platform.phone_invalid", KeyboardAsync, null, cancellationToken);

    private async Task<ReplyMarkup?> KeyboardAsync(Language language, CancellationToken cancellationToken) =>
        new ReplyKeyboardMarkup(KeyboardButton.WithRequestContact(
            await texts.GetAsync("platform.phone_button", language, null, cancellationToken)))
        {
            ResizeKeyboard = true,
            OneTimeKeyboard = true,
        };

    /// <summary>
    /// A document in the person's language, at the address the Mini App links to as well. The landing publishes both
    /// documents together, each in every language.
    /// </summary>
    private static string PageIn(Language language, string privacyUrl, string document)
    {
        var folder = language switch
        {
            Language.Ru => "/ru",
            Language.En => "/en",
            _ => "",
        };
        return new Uri(new Uri(privacyUrl), $"{folder}/{document}/").AbsoluteUri;
    }
}
