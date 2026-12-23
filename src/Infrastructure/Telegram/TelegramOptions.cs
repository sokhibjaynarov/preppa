namespace Preppa.Infrastructure.Telegram;

public sealed class TelegramOptions
{
    public const string SectionName = "Telegram";

    /// <summary>Platform bot (admin Login Widget, cook registration, managed bots). A secret: never log it.</summary>
    public string PlatformBotToken { get; set; } = "";

    /// <summary>Base64 of the 32-byte AES-256 key that encrypts cook bot tokens at rest.</summary>
    public string TokenEncryptionKey { get; set; } = "";

    /// <summary>
    /// Hex of the Ed25519 public key that checks Telegram's own <c>signature</c> on <c>initData</c>. The default is Telegram's
    /// production key (https://core.telegram.org/bots/webapps#validating-data-for-third-party-use); tests set their own.
    /// </summary>
    public string InitDataPublicKey { get; set; } = "e7bf03a2fa4602af4580703d88dda5bb59f32ed8b02a56c187fe7d34caed242d";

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

    /// <summary>
    /// The privacy policy on the landing (<c>https://&lt;landing&gt;/privacy/</c>, the Uzbek page): the platform bot links to it,
    /// and to the terms for cooks beside it, where it asks for a phone. Empty: no links, because the landing publishes the
    /// pages only once a lawyer has read them.
    /// </summary>
    public string PrivacyUrl { get; set; } = "";
}
