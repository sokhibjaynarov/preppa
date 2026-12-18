namespace Preppa.Api.Tests;

/// <summary>Configuration every test host needs to pass startup validation. Test-only values.</summary>
internal static class TestSettings
{
    // 32 bytes of base64; not used outside tests.
    public const string TelegramTokenEncryptionKey = "dGVzdC1rZXktMzItYnl0ZXMtbG9uZy1mb3ItdGVzdHM=";

    public const string TelegramPlatformBotToken = "123456789:test-platform-bot-token";

    // Base64 of "test-jwt-signing-key-for-api-tst" (32 bytes); not used outside tests.
    public const string JwtSigningKey = "dGVzdC1qd3Qtc2lnbmluZy1rZXktZm9yLWFwaS10c3Q=";

    // Base64 of "test-receipts-key-32-bytes-long!" (32 bytes); not used outside tests.
    public const string ReceiptsEncryptionKey = "dGVzdC1yZWNlaXB0cy1rZXktMzItYnl0ZXMtbG9uZyE=";

    // The WLCM webhook signing secret of every test host (step 19c); not used outside tests.
    public const string WlcmWebhookSecret = "test-wlcm-webhook-secret-0123456789";
}
