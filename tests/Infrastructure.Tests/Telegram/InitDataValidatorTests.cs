using Oshpazim.Infrastructure.Telegram.Auth;
using Oshpazim.Tests.Shared;

namespace Oshpazim.Infrastructure.Tests.Telegram;

public sealed class InitDataValidatorTests
{
    private const string Token = "123456:AAAA-test_token";
    private const string OtherToken = "654321:BBBB-other_token";
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    private const string UserJson = """{"id":42,"first_name":"Shoira","last_name":"Aka","username":"shoira","language_code":"uz"}""";

    private static Dictionary<string, string> Fields(DateTimeOffset authDate, string user = UserJson) => new()
    {
        ["auth_date"] = authDate.ToUnixTimeSeconds().ToString(),
        ["query_id"] = "AAH123",
        ["user"] = user,
    };

    private static TelegramAuthResult<TelegramWebAppUser> Run(string initData) =>
        InitDataValidator.Validate(initData, Token, Now, MaxAge);

    private static string WithHash(string signed, string hash) =>
        signed[..signed.LastIndexOf("hash=", StringComparison.Ordinal)] + "hash=" + hash;

    [Fact]
    public void InitData_SignedWithBotToken_ReturnsUser()
    {
        var result = Run(TelegramSigner.SignWebAppData(Token, Fields(Now)));

        Assert.True(result.IsValid);
        Assert.Equal(new TelegramWebAppUser(42, "Shoira", "Aka", "shoira", "uz"), result.Value);
    }

    [Fact]
    public void InitData_TamperedUserField_IsBadHash()
    {
        var signed = TelegramSigner.SignWebAppData(Token, Fields(Now));
        var tampered = signed.Replace(Uri.EscapeDataString("\"id\":42"), Uri.EscapeDataString("\"id\":43"));
        Assert.NotEqual(signed, tampered);

        Assert.Equal(TelegramAuthFailure.BadHash, Run(tampered).Failure);
    }

    [Fact]
    public void InitData_SignedWithOtherBotToken_IsBadHash() =>
        Assert.Equal(TelegramAuthFailure.BadHash, Run(TelegramSigner.SignWebAppData(OtherToken, Fields(Now))).Failure);

    [Fact]
    public void InitData_WithoutHash_IsMissingHash() =>
        Assert.Equal(TelegramAuthFailure.MissingHash, Run("auth_date=1&user=%7B%7D").Failure);

    [Theory]
    [InlineData("zz")]
    [InlineData("abc")]
    [InlineData("0123456789abcdef")]
    public void InitData_HashWithWrongLengthOrChars_IsBadHashNotException(string hash) =>
        Assert.Equal(TelegramAuthFailure.BadHash,
            Run(WithHash(TelegramSigner.SignWebAppData(Token, Fields(Now)), hash)).Failure);

    [Fact]
    public void InitData_NonHexHashOfCorrectLength_IsBadHash() =>
        Assert.Equal(TelegramAuthFailure.BadHash,
            Run(WithHash(TelegramSigner.SignWebAppData(Token, Fields(Now)), new string('g', 64))).Failure);

    [Fact]
    public void InitData_DuplicateKey_IsMalformed()
    {
        var signed = TelegramSigner.SignWebAppData(Token, Fields(Now));

        Assert.Equal(TelegramAuthFailure.Malformed, Run(signed + "&user=%7B%7D").Failure);
    }

    [Theory]
    [InlineData("")]
    [InlineData("%%%")]
    [InlineData("noequals")]
    public void InitData_NotAQueryString_IsMalformed(string input) =>
        Assert.Equal(TelegramAuthFailure.Malformed, Run(input).Failure);

    [Fact]
    public void InitData_LongerThan10Kb_IsMalformed() =>
        Assert.Equal(TelegramAuthFailure.Malformed, Run("a=" + new string('x', 10_240)).Failure);

    [Fact]
    public void InitData_AuthDate24HoursOld_IsValid() =>
        Assert.True(Run(TelegramSigner.SignWebAppData(Token, Fields(Now - MaxAge))).IsValid);

    [Fact]
    public void InitData_AuthDate24HoursAnd1SecondOld_IsExpired() =>
        Assert.Equal(TelegramAuthFailure.Expired,
            Run(TelegramSigner.SignWebAppData(Token, Fields(Now - MaxAge - TimeSpan.FromSeconds(1)))).Failure);

    [Fact]
    public void InitData_AuthDate5MinutesInFuture_IsValid() =>
        Assert.True(Run(TelegramSigner.SignWebAppData(Token, Fields(Now + TimeSpan.FromMinutes(5)))).IsValid);

    [Fact]
    public void InitData_AuthDate6MinutesInFuture_IsFromFuture() =>
        Assert.Equal(TelegramAuthFailure.FromFuture,
            Run(TelegramSigner.SignWebAppData(Token, Fields(Now + TimeSpan.FromMinutes(6)))).Failure);

    [Fact]
    public void InitData_WithoutUser_IsMissingUser()
    {
        var fields = Fields(Now);
        fields.Remove("user");

        Assert.Equal(TelegramAuthFailure.MissingUser, Run(TelegramSigner.SignWebAppData(Token, fields)).Failure);
    }

    [Fact]
    public void InitData_UserWithoutFirstName_IsMalformed() =>
        Assert.Equal(TelegramAuthFailure.Malformed,
            Run(TelegramSigner.SignWebAppData(Token, Fields(Now, """{"id":42}"""))).Failure);

    [Fact]
    public void InitData_UnparseableUser_IsMalformed() =>
        Assert.Equal(TelegramAuthFailure.Malformed,
            Run(TelegramSigner.SignWebAppData(Token, Fields(Now, "not json"))).Failure);

    [Fact]
    public void InitData_WithoutAuthDate_IsMalformed()
    {
        var fields = Fields(Now);
        fields.Remove("auth_date");

        Assert.Equal(TelegramAuthFailure.Malformed, Run(TelegramSigner.SignWebAppData(Token, fields)).Failure);
    }

    [Fact]
    public void InitData_WithSignatureField_IsHashedWithIt()
    {
        var fields = Fields(Now);
        fields["signature"] = "c2lnbmF0dXJl";
        Assert.True(Run(TelegramSigner.SignWebAppData(Token, fields)).IsValid);

        var withoutSignature = Fields(Now);
        Assert.Equal(TelegramAuthFailure.BadHash,
            Run(TelegramSigner.SignWebAppData(Token, fields, hashedFields: withoutSignature)).Failure);
    }

    [Fact]
    public void InitData_ValuesAreFormDecodedBeforeHashing()
    {
        var user = """{"id":42,"first_name":"Шоира опа","photo_url":"https://t.me/i/userpic/a+b.jpg"}""";
        var result = Run(TelegramSigner.SignWebAppData(Token, Fields(Now, user)));

        Assert.True(result.IsValid);
        Assert.Equal("Шоира опа", result.Value!.FirstName);
    }

    [Fact]
    public void InitData_PlusIsDecodedAsSpace()
    {
        var fields = Fields(Now, """{"id":42,"first_name":"A B"}""");
        var signed = TelegramSigner.SignWebAppData(Token, fields).Replace("%20", "+");

        Assert.Equal("A B", Run(signed).Value!.FirstName);
    }
}
