using System.Globalization;
using Preppa.Infrastructure.Telegram.Bots;

namespace Preppa.Api.Telegram.Outbox;

/// <summary>Why a message did not go out, and what that says about trying again.</summary>
/// <param name="Error">For <c>last_error</c>: Telegram's code and words, or a short reason of our own; never a token or the message.</param>
/// <param name="IsFinal">Asking again gives the same answer (a 4xx other than 429, an unknown bot, an unreadable row).</param>
/// <param name="NoChat">The bot may not write to this person: 403 (never pressed Start, or blocked it), 400 "chat not found".</param>
/// <param name="IsBotBroken">The bot itself does not work: 401, a token that cannot be decrypted, no such bot.</param>
/// <param name="ErrorCode">Telegram's error code, if it answered.</param>
/// <param name="RetryAfter">On a 429: the earliest the call may be made again.</param>
public sealed record OutboxFailure(
    string Error, bool IsFinal, bool NoChat = false, bool IsBotBroken = false, int? ErrorCode = null, TimeSpan? RetryAfter = null)
{
    public static OutboxFailure Of(Exception exception) => exception switch
    {
        BotCallFailedException failed => new OutboxFailure(
            $"{failed.ErrorCode?.ToString(CultureInfo.InvariantCulture) ?? "no answer"}: {failed.Description}",
            IsFinal: failed.ErrorCode is >= 400 and < 500 and not 429,
            NoChat: failed.ErrorCode == 403
                || (failed.ErrorCode == 400 && failed.Description?.Contains("chat not found", StringComparison.OrdinalIgnoreCase) == true),
            IsBotBroken: failed.IsUnauthorized || failed.IsTokenUnreadable,
            failed.ErrorCode,
            failed.RetryAfter),
        BotNotFoundException => new OutboxFailure("unknown bot", IsFinal: true, IsBotBroken: true),
        UnreadableMessageException => new OutboxFailure("unreadable message", IsFinal: true),

        // Something nobody thought of: this message waits for its next try, the others go on (its text may quote data).
        _ => new OutboxFailure(exception.GetType().Name, IsFinal: false),
    };
}
