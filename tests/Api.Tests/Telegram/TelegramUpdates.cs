using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Infrastructure.Telegram.Bots;

namespace Oshpazim.Api.Tests.Telegram;

/// <summary>Bot API update JSON, shaped as Telegram sends it, and delivery to <c>POST /tg/{botId}</c>.</summary>
internal static class TelegramUpdates
{
    public const string SecretHeader = "X-Telegram-Bot-Api-Secret-Token";

    private static long _nextUpdateId = 50_000;

    public static long NextUpdateId() => Interlocked.Increment(ref _nextUpdateId);

    public static string PlatformSecret(IServiceProvider services) =>
        services.GetRequiredService<PlatformBot>().WebhookSecret;

    public static long PlatformBotId(IServiceProvider services) => services.GetRequiredService<PlatformBot>().Id;

    public static async Task<HttpResponseMessage> PostAsync(
        HttpClient client, long botId, string? secret, JsonObject update, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/tg/{botId}")
        {
            Content = new StringContent(update.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (secret is not null)
        {
            request.Headers.Add(SecretHeader, secret);
        }

        return await client.SendAsync(request, cancellationToken);
    }

    public static JsonObject User(long id, string firstName = "Malika", string? lastName = null, string? languageCode = "uz", bool isBot = false)
    {
        var user = new JsonObject { ["id"] = id, ["is_bot"] = isBot, ["first_name"] = firstName };
        if (lastName is not null)
        {
            user["last_name"] = lastName;
        }

        if (languageCode is not null)
        {
            user["language_code"] = languageCode;
        }

        return user;
    }

    /// <summary>A private-chat text message from <paramref name="from"/>.</summary>
    public static JsonObject Text(JsonObject from, string text, long? updateId = null) => new()
    {
        ["update_id"] = updateId ?? NextUpdateId(),
        ["message"] = new JsonObject
        {
            ["message_id"] = 1,
            ["date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["from"] = from.DeepClone(),
            ["chat"] = new JsonObject { ["id"] = from["id"]!.GetValue<long>(), ["type"] = "private", ["first_name"] = from["first_name"]!.GetValue<string>() },
            ["text"] = text,
            ["entities"] = text.StartsWith('/')
                ? new JsonArray(new JsonObject { ["type"] = "bot_command", ["offset"] = 0, ["length"] = text.Split(' ')[0].Length })
                : null,
        },
    };

    public static JsonObject Callback(JsonObject from, string data, long? updateId = null) => new()
    {
        ["update_id"] = updateId ?? NextUpdateId(),
        ["callback_query"] = new JsonObject
        {
            ["id"] = Guid.NewGuid().ToString("N"),
            ["from"] = from.DeepClone(),
            ["chat_instance"] = "1",
            ["data"] = data,
        },
    };

    public static JsonObject ManagedBot(long creatorTelegramId, long botId, string username, long? updateId = null) => new()
    {
        ["update_id"] = updateId ?? NextUpdateId(),
        ["managed_bot"] = new JsonObject
        {
            ["user"] = User(creatorTelegramId),
            ["bot"] = new JsonObject { ["id"] = botId, ["is_bot"] = true, ["first_name"] = "Cook bot", ["username"] = username },
        },
    };

    /// <summary>The bot's own membership in a group changed (<paramref name="oldStatus"/> → <paramref name="newStatus"/>).</summary>
    public static JsonObject MyChatMember(
        long botId, long chatId, long fromId, string oldStatus, string newStatus, string title = "IT ofis", string chatType = "supergroup") => new()
    {
        ["update_id"] = NextUpdateId(),
        ["my_chat_member"] = new JsonObject
        {
            ["chat"] = new JsonObject { ["id"] = chatId, ["type"] = chatType, ["title"] = title },
            ["from"] = User(fromId),
            ["date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["old_chat_member"] = Member(botId, oldStatus),
            ["new_chat_member"] = Member(botId, newStatus),
        },
    };

    public static JsonObject Migrate(long oldChatId, long newChatId) => new()
    {
        ["update_id"] = NextUpdateId(),
        ["message"] = new JsonObject
        {
            ["message_id"] = 2,
            ["date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["chat"] = new JsonObject { ["id"] = oldChatId, ["type"] = "group", ["title"] = "IT ofis" },
            ["migrate_to_chat_id"] = newChatId,
        },
    };

    private static JsonObject Member(long botId, string status)
    {
        var member = new JsonObject
        {
            ["status"] = status,
            ["user"] = new JsonObject { ["id"] = botId, ["is_bot"] = true, ["first_name"] = "Cook bot" },
        };
        if (status == "administrator")
        {
            foreach (var right in new[]
            {
                "can_be_edited", "is_anonymous", "can_manage_chat", "can_delete_messages", "can_manage_video_chats",
                "can_restrict_members", "can_promote_members", "can_change_info", "can_invite_users", "can_post_stories",
                "can_edit_stories", "can_delete_stories",
            })
            {
                member[right] = false;
            }
        }

        if (status == "kicked")
        {
            member["until_date"] = 0;
        }

        return member;
    }

    public static AuthenticationHeaderValue Bearer(string token) => new("Bearer", token);
}
