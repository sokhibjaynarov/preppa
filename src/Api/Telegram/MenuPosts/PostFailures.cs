using Oshpazim.Infrastructure.Telegram.Bots;

namespace Oshpazim.Api.Telegram.MenuPosts;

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

/// <summary>
/// Telegram answers most refusals with 400 and tells them apart only by the description (SPEC "Menyu posti",
/// decision 16), so the text decides; the code alone would blame the cook for our bugs.
/// </summary>
public static class PostFailures
{
    private static readonly string[] Forbidden =
    [
        "not enough rights", "have no rights", "need administrator rights", "chat_write_forbidden",
        "chat_send_plain_forbidden", "chat_send_photos_forbidden", "bot was kicked", "bot is not a member",
        "bot was blocked", "chat_restricted",
    ];

    private static readonly string[] NotFound = ["chat not found", "peer_id_invalid", "chat_id_invalid"];

    public static PostFailureKind Classify(BotCallFailedException error)
    {
        var description = error.Description ?? "";
        if (Has(description, "group chat was upgraded to a supergroup"))
        {
            return PostFailureKind.Upgraded;
        }

        if (error.ErrorCode == 403 || Forbidden.Any(phrase => Has(description, phrase)))
        {
            return PostFailureKind.Forbidden;
        }

        return NotFound.Any(phrase => Has(description, phrase)) ? PostFailureKind.NotFound : PostFailureKind.Technical;
    }

    private static bool Has(string description, string phrase) =>
        description.Contains(phrase, StringComparison.OrdinalIgnoreCase);
}
