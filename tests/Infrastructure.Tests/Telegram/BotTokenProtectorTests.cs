using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Oshpazim.Infrastructure.Telegram;

namespace Oshpazim.Infrastructure.Tests.Telegram;

public sealed class BotTokenProtectorTests
{
    private const string Token = "123456:AA-bb_cc";
    private const long BotId = 42;

    private static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private static BotTokenProtector NewProtector(string? key = null) =>
        new(Options.Create(new TelegramOptions { TokenEncryptionKey = key ?? NewKey() }));

    [Fact]
    public void Protect_ThenUnprotect_ReturnsToken()
    {
        var protector = NewProtector();

        var result = protector.Unprotect(BotId, protector.Protect(BotId, Token));

        Assert.Equal(Token, result);
    }

    [Fact]
    public void Protect_SameToken_TwiceGivesDifferentCiphertext()
    {
        var protector = NewProtector();

        Assert.NotEqual(protector.Protect(BotId, Token), protector.Protect(BotId, Token));
    }

    [Fact]
    public void Unprotect_WithOtherBotId_Throws()
    {
        var protector = NewProtector();
        var protectedToken = protector.Protect(BotId, Token);

        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(BotId + 1, protectedToken));
    }

    [Fact]
    public void Unprotect_TamperedByte_Throws()
    {
        var protector = NewProtector();
        var original = protector.Protect(BotId, Token);

        for (var i = 0; i < original.Length; i++)
        {
            var tampered = (byte[])original.Clone();
            tampered[i] ^= 0x01;

            Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(BotId, tampered));
        }
    }

    [Fact]
    public void Unprotect_WithOtherKey_Throws()
    {
        var protectedToken = NewProtector().Protect(BotId, Token);

        Assert.ThrowsAny<CryptographicException>(() => NewProtector().Unprotect(BotId, protectedToken));
    }

    [Fact]
    public void Unprotect_TruncatedInput_Throws()
    {
        var protector = NewProtector();

        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(BotId, new byte[10]));
    }

    [Fact]
    public void Ciphertext_DoesNotContainTokenBytes()
    {
        var protectedToken = NewProtector().Protect(BotId, Token);

        Assert.Equal(1, protectedToken[0]);
        Assert.Equal(1 + 12 + Encoding.UTF8.GetByteCount(Token) + 16, protectedToken.Length);
        Assert.Equal(-1, protectedToken.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Token)));
    }

    [Theory]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAA==")] // 16 bytes
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA==")] // 64 bytes
    [InlineData("not base64!")]
    [InlineData("")]
    public void Options_RejectKeyThatIsNot32Bytes(string base64Key)
    {
        var options = BuildOptions(base64Key, "123456:AA-bb_cc");

        Assert.Throws<OptionsValidationException>(() => options.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no-colon")]
    [InlineData("abc:def")]
    [InlineData("123:bad token")]
    [InlineData("123:abc\n")]
    [InlineData("١٢٣:abc")]
    public void Options_RejectMalformedPlatformBotToken(string token)
    {
        var options = BuildOptions(NewKey(), token);

        Assert.Throws<OptionsValidationException>(() => options.Value);
    }

    [Fact]
    public void Options_AcceptValidSettings()
    {
        var options = BuildOptions(NewKey(), Token);

        Assert.Equal(Token, options.Value.PlatformBotToken);
    }

    private static IOptions<TelegramOptions> BuildOptions(string key, string platformToken)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = "Host=localhost",
                ["Telegram:TokenEncryptionKey"] = key,
                ["Telegram:PlatformBotToken"] = platformToken,
            })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddInfrastructure();
        return services.BuildServiceProvider().GetRequiredService<IOptions<TelegramOptions>>();
    }
}
