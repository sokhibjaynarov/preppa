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

    /// <param name="failureAlert">
    /// The owner alert to queue if Telegram never takes this message (<see cref="OutboxFailureAlert"/>); null: none.
    /// </param>
    /// <param name="alertKey">On an owner alert: the event it reports (<see cref="OutboxMessage.AlertKey"/>).</param>
    public void Send(
        long botId, long chatId, string text, ReplyMarkup? markup = null, OutboxFailureAlert? failureAlert = null, string? alertKey = null)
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

        Add(botId, chatId, SendMessage, payload.ToJsonString(), failureAlert?.ToJson(), alertKey);
    }

    public void Leave(long botId, long chatId) => Add(botId, chatId, LeaveChat, payload: null, failureAlert: null, alertKey: null);

    private void Add(long botId, long chatId, string method, string? payload, string? failureAlert, string? alertKey)
    {
        var now = time.GetUtcNow();
        db.OutboxMessages.Add(new OutboxMessage
        {
            BotId = botId,
            ChatId = chatId,
            Method = method,
            Payload = payload,
            FailureAlert = failureAlert,
            AlertKey = alertKey,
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

/// <summary>
/// An owner alert (<c>message_templates</c> key and values) the outbox sender queues when its message fails for good,
/// e.g. "Deadline xulosasi yuborilmadi" (SPEC "Darhol yuboriladigan ogohlantirishlar"). <see cref="Event"/> names
/// what it reports (<c>summary:&lt;menuId&gt;</c>): every message of that event carries the same alert, and the owners
/// hear about the event once, whichever of its messages fail.
/// </summary>
public sealed record OutboxFailureAlert(string Key, string Event, IReadOnlyDictionary<string, string> Values)
{
    public string ToJson()
    {
        var values = new JsonObject();
        foreach (var (name, value) in Values)
        {
            values[name] = value;
        }

        return new JsonObject { ["key"] = Key, ["event"] = Event, ["values"] = values }.ToJsonString();
    }

    public static OutboxFailureAlert? Read(string? json)
    {
        if (json is null || JsonNode.Parse(json) is not JsonObject root
            || root["key"]?.GetValue<string>() is not { } key || root["event"]?.GetValue<string>() is not { } eventKey)
        {
            return null;
        }

        var values = (root["values"] as JsonObject ?? [])
            .ToDictionary(pair => pair.Key, pair => pair.Value?.GetValue<string>() ?? "");
        return new OutboxFailureAlert(key, eventKey, values);
    }
}
