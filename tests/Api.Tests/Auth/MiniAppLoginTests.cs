using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Auth;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Tests.Shared;

namespace Preppa.Api.Tests.Auth;

public sealed class MiniAppLoginTests(ApiPostgresFixture fixture)
{
    private const string Url = "/api/auth/miniapp";

    public enum Forgery
    {
        RandomText,
        ChangedUser,
        SignedWithOtherToken,
        WithoutTelegramSignature,
        SignedByAnotherKey,
        TelegramSignatureForAnotherBot,
    }

    [Theory]
    [InlineData(Forgery.RandomText)]
    [InlineData(Forgery.ChangedUser)]
    [InlineData(Forgery.SignedWithOtherToken)]
    [InlineData(Forgery.WithoutTelegramSignature)]
    [InlineData(Forgery.SignedByAnotherKey)]
    [InlineData(Forgery.TelegramSignatureForAnotherBot)]
    public async Task ForgedInitData_Returns401(Forgery forgery)
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var telegramId = ApiSeed.NextTelegramId();
        var genuine = SignedInitData(cook.BotToken, telegramId);
        var initData = forgery switch
        {
            Forgery.RandomText => "this is not init data",
            Forgery.ChangedUser => genuine.Replace(
                Uri.EscapeDataString($"\"id\":{telegramId}"),
                Uri.EscapeDataString($"\"id\":{telegramId + 1}"),
                StringComparison.Ordinal),
            Forgery.WithoutTelegramSignature => TelegramSigner.SignWebAppData(
                cook.BotToken, InitDataFields(telegramId), withSignature: false),
            Forgery.SignedByAnotherKey => WithSignature(cook, telegramId, cook.BotId, new byte[32]),
            Forgery.TelegramSignatureForAnotherBot => WithSignature(cook, telegramId, cook.BotId + 1),
            _ => SignedInitData(ApiSeed.NewBotToken(cook.BotId), telegramId),
        };

        if (forgery == Forgery.ChangedUser)
        {
            Assert.NotEqual(genuine, initData);
        }

        var response = await PostAsync(cook.BotId, initData);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>The answer never says which of the two checks failed.</summary>
    [Fact]
    public async Task MissingOrWrongTelegramSignature_AnswersExactlyLikeAWrongHash()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var telegramId = ApiSeed.NextTelegramId();

        var wrongHash = await PostAsync(cook.BotId, SignedInitData(ApiSeed.NewBotToken(cook.BotId), telegramId));
        var missing = await PostAsync(
            cook.BotId, TelegramSigner.SignWebAppData(cook.BotToken, InitDataFields(telegramId), withSignature: false));
        var wrong = await PostAsync(cook.BotId, WithSignature(cook, telegramId, cook.BotId, new byte[32]));

        var expected = await ProblemAsync(wrongHash);
        Assert.Equal(expected, await ProblemAsync(missing));
        Assert.Equal(expected, await ProblemAsync(wrong));
    }

    [Fact]
    public async Task InitDataFromOtherBot_Returns401()
    {
        var botA = await ApiSeed.SeedCookAsync(fixture.Services);
        var botB = await ApiSeed.SeedCookAsync(fixture.Services);
        var initData = SignedInitData(botA.BotToken, ApiSeed.NextTelegramId());

        var toB = await PostAsync(botB.BotId, initData);
        var toA = await PostAsync(botA.BotId, initData);

        Assert.Equal(HttpStatusCode.Unauthorized, toB.StatusCode);
        Assert.Equal(HttpStatusCode.OK, toA.StatusCode);
    }

    [Fact]
    public async Task UnknownBot_Returns401()
    {
        var response = await PostAsync(long.MaxValue - 1, SignedInitData(ApiSeed.NewBotToken(1), ApiSeed.NextTelegramId()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(CookBotStatus.Disabled)]
    [InlineData(CookBotStatus.TokenRevoked)]
    public async Task DisabledOrRevokedBot_Returns401(CookBotStatus status)
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services, status: status);

        var response = await PostAsync(cook.BotId, SignedInitData(cook.BotToken, ApiSeed.NextTelegramId()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AuthDateOlderThan24Hours_Returns401()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var authDate = DateTimeOffset.UtcNow - TimeSpan.FromHours(25);

        var response = await PostAsync(cook.BotId, SignedInitData(cook.BotToken, ApiSeed.NextTelegramId(), authDate: authDate));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(0, "x")]
    [InlineData(-5, "x")]
    [InlineData(1, "")]
    [InlineData(1, "   ")]
    public async Task MissingFields_Returns400(long botId, string initData)
    {
        var response = await PostAsync(botId, initData);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task TooLongInitData_Returns400()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);

        var response = await PostAsync(cook.BotId, new string('a', 8193));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ValidInitData_ReturnsCustomerToken()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var telegramId = ApiSeed.NextTelegramId();

        var response = await PostAsync(cook.BotId, SignedInitData(cook.BotToken, telegramId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal(["customer"], body.Roles);
        Assert.Equal(cook.CookId, body.CookId);
        Assert.True(body.ExpiresAt > DateTimeOffset.UtcNow.AddHours(11));

        var me = await fixture.CreateClient(body.Token).GetAsync("/api/me", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var meBody = JsonSerializer.Deserialize<MeResponse>(
            await me.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(telegramId, meBody.TelegramUserId);
        Assert.Equal(body.UserId, meBody.UserId);
        Assert.Equal(cook.BotId, meBody.BotId);
    }

    [Fact]
    public async Task CookOwner_GetsOnlyTheCookRole_TheCustomerViewIsASeparateSession()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);

        var response = await PostAsync(cook.BotId, SignedInitData(cook.BotToken, cook.OwnerTelegramId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal(cook.OwnerUserId, body.UserId);
        Assert.Equal(["cook"], body.Roles);
    }

    /// <summary>Cook handover: a cook with no owner has no cook in its app; whoever owned it before is a customer.</summary>
    [Fact]
    public async Task OwnerlessCook_ItsFormerOwner_GetsOnlyTheCustomerRole()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        await Owner.OwnerlessSeed.MakeOwnerlessAsync(fixture.Services, cook.CookId);

        var response = await PostAsync(cook.BotId, SignedInitData(cook.BotToken, cook.OwnerTelegramId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["customer"], (await ReadAsync(response)).Roles);
    }

    [Fact]
    public async Task CookInOtherCooksApp_GetsOnlyCustomerRole()
    {
        var cookA = await ApiSeed.SeedCookAsync(fixture.Services);
        var cookB = await ApiSeed.SeedCookAsync(fixture.Services);

        var response = await PostAsync(cookB.BotId, SignedInitData(cookB.BotToken, cookA.OwnerTelegramId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal(["customer"], body.Roles);
        Assert.Equal(cookB.CookId, body.CookId);
        Assert.Equal(cookA.OwnerUserId, body.UserId);
    }

    [Fact]
    public async Task ConcurrentFirstLogins_CreateOneUser()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var telegramId = ApiSeed.NextTelegramId();
        var initData = SignedInitData(cook.BotToken, telegramId);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => PostAsync(cook.BotId, initData)));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        Assert.Equal(1, await db.Users.IgnoreQueryFilters([TenantFilter.Name]).CountAsync(user => user.TelegramUserId == telegramId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RepeatLogin_UpdatesUsernameKeepsFirstName()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var telegramId = ApiSeed.NextTelegramId();
        await PostAsync(cook.BotId, SignedInitData(cook.BotToken, telegramId, firstName: "Ali", username: "ali_old"));

        var second = await PostAsync(cook.BotId, SignedInitData(cook.BotToken, telegramId, firstName: "Valijon", username: "ali_new"));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var user = await FindUserAsync(telegramId);
        Assert.Equal("Ali", user.FirstName);
        Assert.Equal("ali_new", user.Username);
    }

    [Theory]
    [InlineData("ru", Language.Ru)]
    [InlineData("en", Language.Uz)]
    [InlineData(null, Language.Uz)]
    public async Task NewUser_GetsLanguageFromTelegram(string? languageCode, Language expected)
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var telegramId = ApiSeed.NextTelegramId();

        var response = await PostAsync(cook.BotId, SignedInitData(cook.BotToken, telegramId, languageCode: languageCode));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, (await FindUserAsync(telegramId)).Language);
    }

    private async Task<User> FindUserAsync(long telegramId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        return await db.Users.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(user => user.TelegramUserId == telegramId);
    }

    internal static string SignedInitData(
        string botToken,
        long telegramId,
        DateTimeOffset? authDate = null,
        string firstName = "Test",
        string? username = "tester",
        string? languageCode = "uz") =>
        TelegramSigner.SignWebAppData(botToken, InitDataFields(telegramId, authDate, firstName, username, languageCode));

    /// <summary><c>initData</c> with the bot's real <c>hash</c> over a <c>signature</c> Telegram did not make for it.</summary>
    private static string WithSignature(SeededCook cook, long telegramId, long signedForBotId, byte[]? privateKey = null)
    {
        var fields = InitDataFields(telegramId);
        fields["signature"] = TelegramSigner.TelegramSignature(
            signedForBotId.ToString(CultureInfo.InvariantCulture), fields, privateKey);
        return TelegramSigner.SignWebAppData(cook.BotToken, fields);
    }

    private static Dictionary<string, string> InitDataFields(
        long telegramId,
        DateTimeOffset? authDate = null,
        string firstName = "Test",
        string? username = "tester",
        string? languageCode = "uz")
    {
        var user = new Dictionary<string, object>
        {
            ["id"] = telegramId,
            ["first_name"] = firstName,
        };
        if (username is not null)
        {
            user["username"] = username;
        }

        if (languageCode is not null)
        {
            user["language_code"] = languageCode;
        }

        return new Dictionary<string, string>
        {
            ["auth_date"] = (authDate ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            ["query_id"] = Guid.NewGuid().ToString("N"),
            ["user"] = JsonSerializer.Serialize(user),
        };
    }

    /// <summary>Status, content type and the problem body without its <c>traceId</c>, which differs per request.</summary>
    private static async Task<string> ProblemAsync(HttpResponseMessage response)
    {
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!.AsObject();
        body.Remove("traceId");
        return $"{(int)response.StatusCode} {response.Content.Headers.ContentType} {body.ToJsonString()}";
    }

    private Task<HttpResponseMessage> PostAsync(long botId, string initData) =>
        fixture.CreateClient().PostAsJsonAsync(Url, new { botId, initData });

    private static async Task<MiniAppLoginResponse> ReadAsync(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<MiniAppLoginResponse>(
            await response.Content.ReadAsStringAsync(),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
}
