using System.Text.Json.Nodes;
using Telegram.Bot;
using Telegram.Bot.Types;

namespace Preppa.Api.Telegram.Outbox;

/// <summary>Turns a stored message back into its Bot API call.</summary>
public static class OutboxCall
{
    /// <summary>
    /// Reads the row before anything is sent. Whatever is wrong with it (an unknown method, a payload this version cannot
    /// read) is an <see cref="UnreadableMessageException"/>: asking again would not help.
    /// </summary>
    public static Func<ITelegramBotClient, CancellationToken, Task> Read(string method, long chatId, string? payload)
    {
        try
        {
            return ReadCall(method, chatId, payload);
        }
        catch (Exception exception)
        {
            throw new UnreadableMessageException(exception);
        }
    }

    private static Func<ITelegramBotClient, CancellationToken, Task> ReadCall(string method, long chatId, string? payload)
    {
        switch (method)
        {
            case BotOutbox.SendMessage:
                var message = JsonNode.Parse(payload!)!;
                var text = message["text"]!.GetValue<string>();
                var markup = BotOutbox.ReadMarkup(message);
                return (client, ct) => client.SendMessage(chatId, text, replyMarkup: markup, cancellationToken: ct);

            case BotOutbox.SetChatCommands:
                var commands = BotOutbox.ReadCommands(JsonNode.Parse(payload!)!);
                return (client, ct) => client.SetMyCommands(commands, new BotCommandScopeChat { ChatId = chatId }, cancellationToken: ct);

            case BotOutbox.LeaveChat:
                return (client, ct) => client.LeaveChat(chatId, ct);

            default:
                throw new InvalidOperationException($"Outbox method {method} is not supported.");
        }
    }
}

/// <summary>A stored message this version cannot turn into a call. Its text never contains the message.</summary>
public sealed class UnreadableMessageException(Exception inner) : Exception("The stored message cannot be read.", inner);
