namespace Oshpazim.Api.Auth;

/// <summary>Claim names in API JWTs. Inbound claim mapping is off, so these are also the names in the principal.</summary>
public static class AuthClaims
{
    /// <summary><c>users.id</c>.</summary>
    public const string Subject = "sub";

    /// <summary>Telegram user ID.</summary>
    public const string TelegramUserId = "tg_id";

    /// <summary>One claim per role (<see cref="Roles"/>).</summary>
    public const string Role = "role";

    /// <summary>Mini App only: the cook whose app the user opened (the tenant).</summary>
    public const string CookId = "cook_id";

    /// <summary>Mini App only: the bot the app was opened from.</summary>
    public const string BotId = "bot_id";
}
