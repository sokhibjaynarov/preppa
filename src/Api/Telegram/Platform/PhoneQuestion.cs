using Microsoft.Extensions.Options;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Telegram;
using Telegram.Bot.Types.ReplyMarkups;

namespace Preppa.Api.Telegram.Platform;

/// <summary>
/// Where the platform bot asks for a phone, in the registration and in the handover of a cook: the "send my phone"
/// keyboard and, once the privacy policy is published (<see cref="TelegramOptions.PrivacyUrl"/>), the link to it. The link
/// is a line of the text, because a message has one markup and here it is the keyboard.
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
        if (PolicyIn(language) is { } url)
        {
            text += "\n\n" + await texts.GetAsync("platform.privacy_line", language, null, cancellationToken, ("url", url));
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

    /// <summary>The page in the person's language, at the addresses the Mini App links to as well; null while there is none.</summary>
    private string? PolicyIn(Language language)
    {
        if (options.Value.PrivacyUrl is not { Length: > 0 } page)
        {
            return null;
        }

        return language switch
        {
            Language.Ru => new Uri(new Uri(page), "/ru/privacy/").AbsoluteUri,
            Language.En => new Uri(new Uri(page), "/en/privacy/").AbsoluteUri,
            _ => page,
        };
    }
}
