using System.Text.Json;

namespace Oshpazim.Api.Telegram;

/// <summary>
/// The parts of a Bot API <c>Update</c> the webhook reads; every other field is ignored. Plain classes, not
/// records: a record's generated <c>ToString</c> would print a phone number if an update ever reached a log.
/// </summary>
public sealed class TelegramUpdate
{
    /// <summary>Bot API JSON: snake_case names, unknown fields ignored.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public long UpdateId { get; init; }

    public TelegramMessage? Message { get; init; }
}

public sealed class TelegramMessage
{
    /// <summary>Null for messages sent on behalf of a channel.</summary>
    public TelegramUser? From { get; init; }

    public TelegramChat? Chat { get; init; }

    /// <summary>
    /// Present when the message was forwarded. Only its presence matters: a forwarded message keeps the
    /// original content, a contact's <c>user_id</c> included.
    /// </summary>
    public JsonElement? ForwardOrigin { get; init; }

    /// <summary>Present when the message was sent through an inline bot.</summary>
    public TelegramUser? ViaBot { get; init; }

    public TelegramSharedContact? Contact { get; init; }
}

public sealed class TelegramUser
{
    public long Id { get; init; }

    public bool IsBot { get; init; }
}

public sealed class TelegramChat
{
    /// <summary>The type of a one-to-one chat between the user and the bot.</summary>
    public const string PrivateType = "private";

    public long Id { get; init; }

    /// <summary><c>private</c>, <c>group</c>, <c>supergroup</c> or <c>channel</c>.</summary>
    public string? Type { get; init; }
}

/// <summary>A Bot API <c>Contact</c>. Personal data: never logged.</summary>
public sealed class TelegramSharedContact
{
    public string? PhoneNumber { get; init; }

    /// <summary>The Telegram user the contact belongs to; absent for a contact typed in by hand.</summary>
    public long? UserId { get; init; }
}
