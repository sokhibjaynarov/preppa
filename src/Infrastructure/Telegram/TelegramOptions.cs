namespace Oshpazim.Infrastructure.Telegram;

public sealed class TelegramOptions
{
    public const string SectionName = "Telegram";

    /// <summary>Platform bot (admin Login Widget, cook registration, managed bots). A secret: never log it.</summary>
    public string PlatformBotToken { get; set; } = "";

    /// <summary>Base64 of the 32-byte AES-256 key that encrypts cook bot tokens at rest.</summary>
    public string TokenEncryptionKey { get; set; } = "";

    /// <summary>
    /// Public HTTPS origin Telegram posts updates to (webhooks go to <c>{WebhookBaseUrl}/tg/{botId}</c>).
    /// Empty: no webhook is registered (tests, or a developer without a tunnel).
    /// </summary>
    public string WebhookBaseUrl { get; set; } = "";

    /// <summary>
    /// Public HTTPS URL of the Mini App; each bot opens it with <c>?b=&lt;botId&gt;</c>. Empty: bots get no
    /// Mini App menu button or Mini App buttons.
    /// </summary>
    public string MiniAppUrl { get; set; } = "";
}
