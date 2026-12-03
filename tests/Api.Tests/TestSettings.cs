namespace Oshpazim.Api.Tests;

/// <summary>Configuration every test host needs to pass startup validation. Test-only values.</summary>
internal static class TestSettings
{
    // 32 bytes of base64; not used outside tests.
    public const string TelegramTokenEncryptionKey = "dGVzdC1rZXktMzItYnl0ZXMtbG9uZy1mb3ItdGVzdHM=";

    public const string TelegramPlatformBotToken = "123456789:test-platform-bot-token";
}
