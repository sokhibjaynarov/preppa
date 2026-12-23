namespace Preppa.Infrastructure.Telegram.Bots;

/// <summary>
/// A Bot API call failed after any 429 retries; the failure is already in <c>bot_errors</c>. The message names
/// only the method and the error code: never a token, a URL or a request body.
/// </summary>
public sealed class BotCallFailedException(string method, int? errorCode, string? description, TimeSpan? retryAfter = null)
    : Exception($"Telegram {method} failed with error code {errorCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}.")
{
    /// <summary>Telegram's <c>error_code</c> (an HTTP status), or null when no answer came back.</summary>
    public int? ErrorCode { get; } = errorCode;

    /// <summary>Telegram's <c>description</c>, or a short local reason when no answer came back.</summary>
    public string? Description { get; } = description;

    public string Method { get; } = method;

    /// <summary>On a 429: Telegram's <c>retry_after</c>, the earliest the call may be made again.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;

    /// <summary>
    /// Telegram answered 2xx: it did what was asked, only its answer broke off or cannot be read. A message sent like this
    /// has arrived and must not go out again.
    /// </summary>
    public bool WasTaken => ErrorCode is >= 200 and < 300;

    /// <summary>Telegram rejected the token: revoked, replaced or deleted.</summary>
    public bool IsUnauthorized => ErrorCode == 401;

    /// <summary>
    /// The bot's stored token cannot be decrypted (a damaged row, or another encryption key), so Telegram was not asked.
    /// Not <see cref="IsUnauthorized"/>: with a wrong key every bot fails like this, and none of them is revoked.
    /// </summary>
    public bool IsTokenUnreadable { get; init; }
}
