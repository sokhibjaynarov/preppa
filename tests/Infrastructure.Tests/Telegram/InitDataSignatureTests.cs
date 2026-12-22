using Preppa.Infrastructure.Telegram;
using Preppa.Infrastructure.Telegram.Auth;

namespace Preppa.Infrastructure.Tests.Telegram;

/// <summary>
/// Both checks of <c>initData</c> against data Telegram's production servers really signed: the vector two libraries publish
/// (MIT), tma.js <c>packages/init-data/test/fixtures.ts</c> and init-data-golang <c>validate_third_party_test.go</c>.
/// <c>TelegramSigner</c> is ours, so agreeing with it alone would not show that real users can sign in.
/// </summary>
public sealed class InitDataSignatureTests
{
    private const long PublishedBotId = 7342037359;

    private const string PublishedInitData =
        "user=%7B%22id%22%3A279058397%2C%22first_name%22%3A%22Vladislav%20%2B%20-%20%3F%20%5C%2F%22%2C%22last_name%22%3A%22Kibenko%22%2C%22username%22%3A%22vdkfrost%22%2C%22language_code%22%3A%22ru%22%2C%22is_premium%22%3Atrue%2C%22allows_write_to_pm%22%3Atrue%2C%22photo_url%22%3A%22https%3A%5C%2F%5C%2Ft.me%5C%2Fi%5C%2Fuserpic%5C%2F320%5C%2F4FPEE4tmP3ATHa57u6MqTDih13LTOiMoKoLDRG4PnSA.svg%22%7D"
        + "&chat_instance=8134722200314281151&chat_type=private&auth_date=1733584787"
        + "&signature=zL-ucjNyREiHDE8aihFwpfR9aggP2xiAo3NSpfe-p7IbCisNlDKlo7Kb6G4D0Ao2mBrSgEk4maLSdv6MLIlADQ"
        + "&hash=2174df5b000556d044f3f020384e879c8efcab55ddea2ced4eb752e93e7080d6";

    /// <summary><c>HMAC_SHA256("WebAppData", token)</c> of that bot, published in the same file.</summary>
    private const string PublishedHmacSecret = "c0881d6d547967540dcb06d7378a2c2b2c79a8f915ae70a4a37a8a04de0da32b";

    /// <summary>Telegram's test environment signs with another key (same documentation page).</summary>
    private const string TestEnvironmentPublicKey = "40055058a4ee38156a06562e52eece92a771bcd8346a8c4615cb7376eddf72ec";

    private static readonly byte[] ProductionPublicKey = Convert.FromHexString(new TelegramOptions().InitDataPublicKey);

    private static Dictionary<string, string> Published() => WebAppSignature.Parse(PublishedInitData)!;

    [Fact]
    public void RealInitData_PassesTelegramsSignatureCheck_WithTheDefaultKey() =>
        Assert.Null(InitDataSignature.Verify(Published(), PublishedBotId, ProductionPublicKey));

    /// <summary>The bot's <c>hash</c> covers the <c>signature</c> field too: without it the same data fails.</summary>
    [Fact]
    public void RealInitData_PassesTheHashCheck_OnlyTogetherWithTheSignatureField()
    {
        var secret = Convert.FromHexString(PublishedHmacSecret);
        var withoutSignature = Published();
        withoutSignature.Remove("signature");

        Assert.Null(WebAppSignature.Verify(Published(), secret));
        Assert.Equal(TelegramAuthFailure.BadHash, WebAppSignature.Verify(withoutSignature, secret));
    }

    [Fact]
    public void RealInitData_ForAnotherBot_IsBadSignature() =>
        Assert.Equal(
            TelegramAuthFailure.BadSignature,
            InitDataSignature.Verify(Published(), PublishedBotId + 1, ProductionPublicKey));

    [Fact]
    public void RealInitData_WithTheKeyOfTheTestEnvironment_IsBadSignature() =>
        Assert.Equal(
            TelegramAuthFailure.BadSignature,
            InitDataSignature.Verify(Published(), PublishedBotId, Convert.FromHexString(TestEnvironmentPublicKey)));

    [Theory]
    [InlineData("auth_date", "1733584788")]
    [InlineData("chat_type", "group")]
    [InlineData("user", """{"id":279058398}""")]
    [InlineData("start_param", "m_1")]
    [InlineData("signature", "zL-ucjNyREiHDE8aihFwpfR9aggP2xiAo3NSpfe-p7IbCisNlDKlo7Kb6G4D0Ao2mBrSgEk4maLSdv6MLIlADA")]
    public void RealInitData_WithOneFieldChangedOrAdded_IsBadSignature(string field, string value)
    {
        var fields = Published();
        fields[field] = value;

        Assert.Equal(
            TelegramAuthFailure.BadSignature,
            InitDataSignature.Verify(fields, PublishedBotId, ProductionPublicKey));
    }

    [Fact]
    public void RealInitData_WithoutTheSignature_IsMissingSignature()
    {
        var fields = Published();
        fields.Remove("signature");

        Assert.Equal(
            TelegramAuthFailure.MissingSignature,
            InitDataSignature.Verify(fields, PublishedBotId, ProductionPublicKey));
    }

    /// <summary>Telegram signs the fields without <c>hash</c>, so this check says nothing about it: both checks are needed.</summary>
    [Fact]
    public void TelegramsSignature_DoesNotCoverTheHash()
    {
        var fields = Published();
        fields["hash"] = new string('0', 64);

        Assert.Null(InitDataSignature.Verify(fields, PublishedBotId, ProductionPublicKey));
    }
}
