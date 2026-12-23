using System.Globalization;
using Preppa.Infrastructure.Telegram.Bots;

namespace Preppa.Api.Telegram.MenuPosts;

/// <summary>Why Telegram refused a menu post, as the cook (or, for our own bugs, the owner) needs to hear it.</summary>
public enum PostFailureKind
{
    /// <summary>The bot is not in the group, was kicked, or may not write (or send media) there: the cook can fix it.</summary>
    Forbidden,

    /// <summary>Telegram does not know the chat (deleted group, wrong id).</summary>
    NotFound,

    /// <summary>The group became a supergroup: it has a new chat id and the bot must be linked again.</summary>
    Upgraded,

    /// <summary>Anything else: a request we got wrong. Sentry and the owners hear of it; the cook sees "technical error".</summary>
    Technical,
}

/// <summary>Why a menu post is not out, for the cook's menu screen (the bot's message to the cook says the same).</summary>
public enum MenuPostReason
{
    /// <summary>The deadline passed before the post could go out.</summary>
    Deadline,

    /// <inheritdoc cref="PostFailureKind.Forbidden"/>
    Forbidden,

    /// <inheritdoc cref="PostFailureKind.NotFound"/>
    NotFound,

    /// <inheritdoc cref="PostFailureKind.Upgraded"/>
    Upgraded,

    /// <summary>Telegram did not answer, or answered with an error of its own; a pending post is tried again.</summary>
    NoAnswer,

    /// <inheritdoc cref="PostFailureKind.Technical"/>
    Technical,
}

/// <summary>
/// Telegram answers most refusals with 400 and tells them apart only by the description (SPEC "Menyu posti",
/// decision 16), so the text decides; the code alone would blame the cook for our bugs. What is written into
/// <c>menu_posts.error</c> (<see cref="Describe"/> or one of the constants) is read back by <see cref="ReasonOf"/>.
/// </summary>
public static class PostFailures
{
    public const string DeadlinePassed = "deadline passed before sending";
    public const string NotInGroup = "the bot is not in the group";
    public const string BotGone = "the cook's bot is gone";
    public const string DeadToken = "the bot's token no longer works";

    private const string NoAnswer = "no answer";

    private static readonly string[] Forbidden =
    [
        "not enough rights", "have no rights", "need administrator rights", "chat_write_forbidden",
        "chat_send_plain_forbidden", "chat_send_photos_forbidden", "bot was kicked", "bot is not a member",
        "bot was blocked", "chat_restricted",
    ];

    private static readonly string[] NotFound = ["chat not found", "peer_id_invalid", "chat_id_invalid"];

    /// <summary>Only Telegram's own error code and description: never anything that could carry the token.</summary>
    public static string Describe(BotCallFailedException error) =>
        $"{error.ErrorCode?.ToString(CultureInfo.InvariantCulture) ?? NoAnswer}: {error.Description}";

    /// <summary>The reason in a post's stored error; null when it has none.</summary>
    public static MenuPostReason? ReasonOf(string? error)
    {
        switch (error)
        {
            case null: return null;
            case DeadlinePassed: return MenuPostReason.Deadline;
            case NotInGroup or BotGone: return MenuPostReason.Forbidden;
            case DeadToken: return MenuPostReason.Technical;
        }

        var parts = error.Split(": ", 2);
        if (parts[0] == NoAnswer || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var code) || code is 429 or >= 500)
        {
            return MenuPostReason.NoAnswer;
        }

        return Classify(code, parts.Length > 1 ? parts[1] : "") switch
        {
            PostFailureKind.Forbidden => MenuPostReason.Forbidden,
            PostFailureKind.NotFound => MenuPostReason.NotFound,
            PostFailureKind.Upgraded => MenuPostReason.Upgraded,
            _ => MenuPostReason.Technical,
        };
    }

    public static PostFailureKind Classify(BotCallFailedException error) => Classify(error.ErrorCode, error.Description ?? "");

    private static PostFailureKind Classify(int? code, string description)
    {
        if (Has(description, "group chat was upgraded to a supergroup"))
        {
            return PostFailureKind.Upgraded;
        }

        if (code == 403 || Forbidden.Any(phrase => Has(description, phrase)))
        {
            return PostFailureKind.Forbidden;
        }

        return NotFound.Any(phrase => Has(description, phrase)) ? PostFailureKind.NotFound : PostFailureKind.Technical;
    }

    private static bool Has(string description, string phrase) =>
        description.Contains(phrase, StringComparison.OrdinalIgnoreCase);
}
