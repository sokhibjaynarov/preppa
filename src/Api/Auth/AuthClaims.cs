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

    /// <summary>
    /// "Oshpaz nomidan kirish": the <c>impersonation_sessions.id</c> of an admin acting as the cook. Its token is a cook
    /// token whose <see cref="Subject"/> is the admin's <c>users.id</c>; every request re-checks the session
    /// (<see cref="AdminTokenRevalidation"/>), and the cook panel gate (<see cref="TenantEndpointExtensions.RequireCookTenant"/>)
    /// refuses writes in a read-only session and the actions no admin may take as the cook.
    /// </summary>
    public const string Impersonation = "imp";

    /// <summary><c>true</c> when the impersonation session may write (owner only, chosen at the start).</summary>
    public const string ImpersonationWrite = "imp_write";

    /// <summary>
    /// The admin's role (<c>owner</c> or <c>support</c>) when the impersonation code was exchanged: a session lives only
    /// while <c>admin_users</c> still has that role (plan decision 5: any role change ends it).
    /// </summary>
    public const string ImpersonationRole = "imp_role";
}
