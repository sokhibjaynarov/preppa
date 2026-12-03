using System.Text.Json;
using System.Text.Json.Nodes;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Telegram.Bot;
using Telegram.Bot.Types.ReplyMarkups;

namespace Oshpazim.Api.Telegram.Outbox;

/// <summary>
/// Bot API calls that change something in Telegram (messages, leaving a chat) are queued here, in the caller's
/// transaction (SPEC "Texnik qoidalar": every bot has a send queue). The caller's <c>SaveChanges</c> writes them;
/// <see cref="OutboxSender"/> sends them after the commit and retries failures.
/// </summary>
public sealed class BotOutbox(OshpazimDbContext db, TimeProvider time, AfterCommit afterCommit, OutboxSignal signal)
{
    public const string SendMessage = "sendMessage";

    public const string LeaveChat = "leaveChat";

    public void Send(long botId, long chatId, string text, ReplyMarkup? markup = null)
    {
        var payload = new JsonObject { ["text"] = text };
        if (markup is not null)
        {
            payload["markup_type"] = markup switch
            {
                InlineKeyboardMarkup => "inline",
                ReplyKeyboardMarkup => "keyboard",
                ReplyKeyboardRemove => "remove",
                _ => throw new ArgumentException($"Unsupported reply markup {markup.GetType().Name}.", nameof(markup)),
            };
            payload["reply_markup"] = JsonSerializer.SerializeToNode(markup, markup.GetType(), JsonBotAPI.Options);
        }

        Add(botId, chatId, SendMessage, payload.ToJsonString());
    }

    public void Leave(long botId, long chatId) => Add(botId, chatId, LeaveChat, payload: null);

    private void Add(long botId, long chatId, string method, string? payload)
    {
        var now = time.GetUtcNow();
        db.OutboxMessages.Add(new OutboxMessage
        {
            BotId = botId,
            ChatId = chatId,
            Method = method,
            Payload = payload,
            NextAttemptAt = now,
            CreatedAt = now,
        });
        afterCommit.Add(signal.Notify);
    }

    /// <summary>The reply markup stored by <see cref="Send"/>, or null.</summary>
    public static ReplyMarkup? ReadMarkup(JsonNode payload) => payload["markup_type"]?.GetValue<string>() switch
    {
        "inline" => payload["reply_markup"].Deserialize<InlineKeyboardMarkup>(JsonBotAPI.Options),
        "keyboard" => payload["reply_markup"].Deserialize<ReplyKeyboardMarkup>(JsonBotAPI.Options),
        "remove" => payload["reply_markup"].Deserialize<ReplyKeyboardRemove>(JsonBotAPI.Options),
        _ => null,
    };
}
