namespace Oshpazim.Infrastructure.Telegram;

public sealed class TelegramOptions
{
    public const string SectionName = "Telegram";

    /// <summary>Platform bot (admin Login Widget). A secret: never log it.</summary>
    public string PlatformBotToken { get; set; } = "";

    /// <summary>Base64 of the 32-byte AES-256 key that encrypts cook bot tokens at rest.</summary>
    public string TokenEncryptionKey { get; set; } = "";
}
