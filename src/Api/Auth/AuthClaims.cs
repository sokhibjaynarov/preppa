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

    /// <summary>
    /// <c>true</c> on the cook's read-only "customer view" session (<c>POST /api/auth/miniapp/preview</c>): a customer
    /// session that every writing <c>/api/customer</c> endpoint refuses with 403 <c>cook_preview</c>.
    /// </summary>
    public const string Preview = "preview";
}
