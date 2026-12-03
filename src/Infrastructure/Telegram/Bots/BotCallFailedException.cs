namespace Oshpazim.Infrastructure.Telegram.Bots;

/// <summary>
/// A Bot API call failed after any 429 retries; the failure is already in <c>bot_errors</c>. The message names
/// only the method and the error code: never a token, a URL or a request body.
/// </summary>
public sealed class BotCallFailedException(string method, int? errorCode, string? description)
    : Exception($"Telegram {method} failed with error code {errorCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}.")
{
    /// <summary>Telegram's <c>error_code</c> (an HTTP status), or null when no answer came back.</summary>
    public int? ErrorCode { get; } = errorCode;

    /// <summary>Telegram's <c>description</c>, or a short local reason when no answer came back.</summary>
    public string? Description { get; } = description;

    public string Method { get; } = method;

    /// <summary>Telegram rejected the token: revoked, replaced or deleted.</summary>
    public bool IsUnauthorized => ErrorCode == 401;
}
