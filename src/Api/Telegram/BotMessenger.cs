using Oshpazim.Infrastructure.Telegram.Bots;
using Telegram.Bot;
using Telegram.Bot.Types.ReplyMarkups;

namespace Oshpazim.Api.Telegram;

/// <summary>
/// Best-effort messages from webhook handlers and workers: a failed send is already in <c>bot_errors</c> (the
/// gateway records it), so it never fails the update and makes Telegram redeliver it.
/// </summary>
public sealed class BotMessenger(BotGateway gateway, ILogger<BotMessenger> logger)
{
    public async Task<bool> TrySendAsync(
        BotTarget bot,
        long chatId,
        string text,
        InlineKeyboardMarkup? markup,
        CancellationToken cancellationToken)
    {
        try
        {
            await gateway.CallAsync(
                bot,
                chatId,
                "sendMessage",
                (client, token) => client.SendMessage(chatId, text, replyMarkup: markup, cancellationToken: token),
                cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is BotCallFailedException or BotNotFoundException)
        {
            logger.LogInformation(
                "Message from bot {BotId} to chat {ChatId} not sent: {Reason}.",
                bot.BotId,
                chatId,
                exception.GetType().Name);
            return false;
        }
    }
}
