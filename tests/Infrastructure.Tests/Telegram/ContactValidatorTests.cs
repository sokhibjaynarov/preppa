using Oshpazim.Infrastructure.Telegram.Auth;
using Oshpazim.Tests.Shared;

namespace Oshpazim.Infrastructure.Tests.Telegram;

public sealed class ContactValidatorTests
{
    private const string Token = "123456:AAAA-test_token";
    private const string OtherToken = "654321:BBBB-other_token";

    private static Dictionary<string, string> Fields() => new()
    {
        ["contact"] = """{"phone_number":"998901234567","first_name":"Shoira","user_id":7}""",
        ["auth_date"] = "1000", // old on purpose: contact auth_date is not checked
    };

    [Fact]
    public void Contact_SignedWithBotToken_ReturnsUserIdAndPhone()
    {
        var result = ContactValidator.Validate(TelegramSigner.SignWebAppData(Token, Fields()), Token);

        Assert.True(result.IsValid);
        Assert.Equal(new TelegramContact(7, "998901234567"), result.Value);
    }

    [Fact]
    public void Contact_SignedWithOtherBotToken_IsBadHash() =>
        Assert.Equal(TelegramAuthFailure.BadHash,
            ContactValidator.Validate(TelegramSigner.SignWebAppData(OtherToken, Fields()), Token).Failure);

    [Fact]
    public void Contact_WithoutContactField_IsMalformed()
    {
        var fields = Fields();
        fields.Remove("contact");

        Assert.Equal(TelegramAuthFailure.Malformed,
            ContactValidator.Validate(TelegramSigner.SignWebAppData(Token, fields), Token).Failure);
    }

    [Fact]
    public void Contact_WithoutHash_IsMissingHash() =>
        Assert.Equal(TelegramAuthFailure.MissingHash, ContactValidator.Validate("auth_date=1", Token).Failure);
}
