using Preppa.Infrastructure.Telegram.Auth;
using Preppa.Tests.Shared;

namespace Preppa.Infrastructure.Tests.Telegram;

public sealed class LoginWidgetValidatorTests
{
    private const string Token = "123456:AAAA-platform_token";
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

    private static Dictionary<string, string> Fields(DateTimeOffset authDate) => new()
    {
        ["id"] = "99",
        ["first_name"] = "Admin",
        ["username"] = "admin_uz",
        ["auth_date"] = authDate.ToUnixTimeSeconds().ToString(),
    };

    private static TelegramAuthResult<TelegramLoginUser> Run(IReadOnlyDictionary<string, string> fields) =>
        LoginWidgetValidator.Validate(fields, Token, Now, MaxAge);

    [Fact]
    public void LoginWidget_SignedWithPlatformToken_ReturnsUser()
    {
        var result = Run(TelegramSigner.SignLoginWidget(Token, Fields(Now)));

        Assert.True(result.IsValid);
        Assert.Equal(new TelegramLoginUser(99, "Admin", "admin_uz"), result.Value);
    }

    [Fact]
    public void LoginWidget_TamperedId_IsBadHash()
    {
        var signed = TelegramSigner.SignLoginWidget(Token, Fields(Now));
        signed["id"] = "100";

        Assert.Equal(TelegramAuthFailure.BadHash, Run(signed).Failure);
    }

    [Fact]
    public void LoginWidget_SignedWithWebAppScheme_IsBadHash()
    {
        var fields = Fields(Now);
        fields["hash"] = TelegramSigner.SignWebAppData(Token, fields, withSignature: false).Split("hash=")[1];

        Assert.Equal(TelegramAuthFailure.BadHash, Run(fields).Failure);
    }

    [Fact]
    public void LoginWidget_WithoutHash_IsMissingHash() =>
        Assert.Equal(TelegramAuthFailure.MissingHash, Run(Fields(Now)).Failure);

    [Fact]
    public void LoginWidget_AuthDateExactlyMaxAgeOld_IsValid() =>
        Assert.True(Run(TelegramSigner.SignLoginWidget(Token, Fields(Now - MaxAge))).IsValid);

    [Fact]
    public void LoginWidget_AuthDateMaxAgeAnd1SecondOld_IsExpired() =>
        Assert.Equal(TelegramAuthFailure.Expired,
            Run(TelegramSigner.SignLoginWidget(Token, Fields(Now - MaxAge - TimeSpan.FromSeconds(1)))).Failure);

    [Fact]
    public void LoginWidget_AuthDate6MinutesInFuture_IsFromFuture() =>
        Assert.Equal(TelegramAuthFailure.FromFuture,
            Run(TelegramSigner.SignLoginWidget(Token, Fields(Now + TimeSpan.FromMinutes(6)))).Failure);

    [Fact]
    public void LoginWidget_NonNumericId_IsMalformed()
    {
        var fields = Fields(Now);
        fields["id"] = "abc";

        Assert.Equal(TelegramAuthFailure.Malformed, Run(TelegramSigner.SignLoginWidget(Token, fields)).Failure);
    }
}
