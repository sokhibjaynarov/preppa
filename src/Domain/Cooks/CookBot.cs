namespace Oshpazim.Domain.Cooks;

/// <summary>The cook's managed Telegram bot.</summary>
public sealed class CookBot : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    /// <summary>Telegram bot id; the webhook path is <c>/tg/{BotId}</c>.</summary>
    public long BotId { get; set; }

    public required string Username { get; set; }

    /// <summary>Bot token, AES-GCM encrypted. Never logged or returned by any API.</summary>
    public required byte[] TokenEncrypted { get; set; }

    /// <summary>Expected <c>X-Telegram-Bot-Api-Secret-Token</c> for this bot's webhook.</summary>
    public required string WebhookSecret { get; set; }

    public CookBotStatus Status { get; set; } = CookBotStatus.Active;

    /// <summary>
    /// When every set-up step (<see cref="CookBotSetupStep"/>) was last done. Null while any step is open: a new bot, a
    /// new token, or a changed profile.
    /// </summary>
    public DateTimeOffset? ProfileSyncedAt { get; set; }

    /// <summary>
    /// Whether the bot has a Main Mini App (<c>getMe</c> → <c>has_main_web_app</c>). It is enabled only in
    /// BotFather; without it a group post opens the Mini App through the bot's private chat. Null: not read yet.
    /// </summary>
    public bool? HasMainWebApp { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>PostgreSQL <c>xmin</c>: a save over a row someone else changed meanwhile fails instead of overwriting.</summary>
    public uint Version { get; set; }
}
