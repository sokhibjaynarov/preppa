using Preppa.Infrastructure.Telegram.Bots;
using Telegram.Bot.Types.ReplyMarkups;

namespace Preppa.Api.Telegram.Platform;

/// <summary>
/// "Botimni yaratish": a fresh request (<see cref="BotCreationRequests"/>) for one person, and the button that opens
/// Telegram's bot creation with it. Only for the cook: a bot anybody else creates stays in their Telegram account.
/// </summary>
public sealed class CreateBotButton(BotCreationRequests requests, PlatformBot platform, BotTexts texts)
{
    /// <summary>
    /// The request is saved with the caller's changes. The link carries the platform bot's name, which must be known before
    /// a transaction begins: an update of the platform bot sees to it (<see cref="PlatformUpdateHandler.PrepareAsync"/>),
    /// any other caller with a transaction calls <see cref="PrepareAsync"/> first.
    /// </summary>
    public async Task<MarkupFactory> ForAsync(long telegramUserId, long cookId, string displayName, CancellationToken cancellationToken)
    {
        var suggested = requests.Issue(cookId, displayName, [telegramUserId]);
        var link = BotUsernames.NewBotLink(await platform.GetUsernameAsync(cancellationToken), suggested, displayName);
        return async (language, ct) => new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl(
            await texts.GetAsync("platform.create_bot_button", language, null, ct), link));
    }

    /// <summary>Asks Telegram for the platform bot's name now, unless it is known already.</summary>
    /// <exception cref="BotCallFailedException">Telegram refused the call, or no answer came back.</exception>
    public Task PrepareAsync(CancellationToken cancellationToken) => platform.GetUsernameAsync(cancellationToken).AsTask();
}
