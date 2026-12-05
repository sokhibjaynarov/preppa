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

    /// <summary>A contact shared in the private chat (the "send my phone" button sends the user's own).</summary>
    public static JsonObject Contact(JsonObject from, long? contactUserId, string phone, bool forwarded = false)
    {
        var fromId = from["id"]!.GetValue<long>();
        var contact = new JsonObject { ["phone_number"] = phone, ["first_name"] = "Test" };
        if (contactUserId is long id)
        {
            contact["user_id"] = id;
        }

        var message = PrivateMessage(from);
        message["contact"] = contact;
        if (forwarded)
        {
            message["forward_origin"] = new JsonObject
            {
                ["type"] = "user",
                ["date"] = DateTimeOffset.UtcNow.AddYears(-1).ToUnixTimeSeconds(),
                ["sender_user"] = User(fromId),
            };
        }

        return new JsonObject { ["update_id"] = NextUpdateId(), ["message"] = message };
    }

    /// <summary>A location the user sent in the bot's private chat (the <c>request_location</c> button).</summary>
    public static JsonObject Location(JsonObject from, double lat, double lng, bool forwarded = false)
    {
        var message = PrivateMessage(from);
        message["location"] = new JsonObject { ["latitude"] = lat, ["longitude"] = lng };
        if (forwarded)
        {
            message["forward_origin"] = new JsonObject
            {
                ["type"] = "user",
                ["date"] = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds(),
                ["sender_user"] = User(from["id"]!.GetValue<long>() + 1),
            };
        }

        return new JsonObject { ["update_id"] = NextUpdateId(), ["message"] = message };
    }

    /// <summary>A location posted in a group.</summary>
    public static JsonObject GroupLocation(long chatId, long fromId, double lat, double lng) => new()
    {
        ["update_id"] = NextUpdateId(),
        ["message"] = new JsonObject
        {
            ["message_id"] = 5,
            ["date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["from"] = User(fromId),
            ["chat"] = new JsonObject { ["id"] = chatId, ["type"] = "supergroup", ["title"] = "IT Park" },
            ["location"] = new JsonObject { ["latitude"] = lat, ["longitude"] = lng },
        },
    };

    /// <summary>The service message Telegram sends the bot when the user grants the Mini App's <c>requestWriteAccess</c>.</summary>
    public static JsonObject WriteAccessAllowed(JsonObject from)
    {
        var message = PrivateMessage(from);
        message["write_access_allowed"] = new JsonObject { ["from_request"] = true };
        return new JsonObject { ["update_id"] = NextUpdateId(), ["message"] = message };
    }

    /// <summary>A photo sent in the private chat; Telegram lists the sizes smallest first.</summary>
    public static JsonObject Photo(JsonObject from, string largestFileId = "photo-large")
    {
        var message = PrivateMessage(from);
        message["photo"] = new JsonArray(
            new JsonObject { ["file_id"] = "photo-small", ["file_unique_id"] = "ps", ["width"] = 90, ["height"] = 90 },
            new JsonObject { ["file_id"] = largestFileId, ["file_unique_id"] = "pl", ["width"] = 800, ["height"] = 800 });
        return new JsonObject { ["update_id"] = NextUpdateId(), ["message"] = message };
    }

    /// <summary>A text message in a group, e.g. the <c>/start@bot g_&lt;token&gt;</c> that <c>startgroup</c> sends.</summary>
    public static JsonObject GroupText(long chatId, long fromId, string text, string title = "IT ofis", string chatType = "supergroup") => new()
    {
        ["update_id"] = NextUpdateId(),
        ["message"] = new JsonObject
        {
            ["message_id"] = 3,
            ["date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["from"] = User(fromId),
            ["chat"] = new JsonObject { ["id"] = chatId, ["type"] = chatType, ["title"] = title },
            ["text"] = text,
            ["entities"] = new JsonArray(new JsonObject { ["type"] = "bot_command", ["offset"] = 0, ["length"] = text.Split(' ')[0].Length }),
        },
    };

    private static JsonObject PrivateMessage(JsonObject from) => new()
    {
        ["message_id"] = 4,
        ["date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        ["from"] = from.DeepClone(),
        ["chat"] = new JsonObject { ["id"] = from["id"]!.GetValue<long>(), ["type"] = "private", ["first_name"] = from["first_name"]!.GetValue<string>() },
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
