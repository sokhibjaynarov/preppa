using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Preppa.Api.Auth;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Users;

namespace Preppa.Api.Tests.Auth;

public sealed class JwtAuthenticationTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private JwtIssuer Issuer => fixture.Services.GetRequiredService<JwtIssuer>();

    [Fact]
    public async Task Me_WithoutToken_Returns401()
    {
        using var client = fixture.CreateClient();

        using var response = await client.GetAsync("/api/me", Ct);

        await AssertUnauthorizedWithoutReasonAsync(response);
    }

    [Fact]
    public async Task Me_WithGarbageToken_Returns401()
    {
        using var client = fixture.CreateClient("not-a-jwt");

        using var response = await client.GetAsync("/api/me", Ct);

        await AssertUnauthorizedWithoutReasonAsync(response);
    }

    [Fact]
    public async Task Me_WithTokenSignedByOtherKey_Returns401()
    {
        var token = TestTokens.Sign(TestTokens.MiniAppClaims("customer"), base64Key: TestTokens.OtherSigningKey);
        using var client = fixture.CreateClient(token);

        using var response = await client.GetAsync("/api/me", Ct);

        await AssertUnauthorizedWithoutReasonAsync(response);
    }

    [Fact]
    public async Task Me_WithExpiredToken_Returns401()
    {
        // Expired a minute ago: beyond the 30 s clock skew.
        var lifetime = TimeSpan.FromHours(12);
        var token = TestTokens.Sign(
            TestTokens.MiniAppClaims("customer"),
            issuedAt: DateTimeOffset.UtcNow - lifetime - TimeSpan.FromMinutes(1),
            lifetime: lifetime);
        using var client = fixture.CreateClient(token);

        using var response = await client.GetAsync("/api/me", Ct);

        await AssertUnauthorizedWithoutReasonAsync(response);
    }

    [Fact]
    public async Task Me_WithAlgNoneToken_Returns401()
    {
        using var client = fixture.CreateClient(TestTokens.Unsigned(TestTokens.MiniAppClaims("customer")));

        using var response = await client.GetAsync("/api/me", Ct);

        await AssertUnauthorizedWithoutReasonAsync(response);
    }

    /// <summary>Control for the rejected hand-built tokens above, and the claim-name contract.</summary>
    [Fact]
    public async Task Me_WithHandBuiltTokenSignedByApiKey_ReturnsClaims()
    {
        // A cook token is checked against the cook's owner on every request: the claims name a real cook and its owner.
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var claims = TestTokens.MiniAppClaims("customer", "cook");
        claims["sub"] = cook.OwnerUserId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        claims["tg_id"] = cook.OwnerTelegramId;
        claims["cook_id"] = cook.CookId;
        claims["bot_id"] = cook.BotId;
        using var client = fixture.CreateClient(TestTokens.Sign(claims));

        using var response = await client.GetAsync("/api/me", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var me = body.RootElement;
        Assert.Equal(cook.OwnerUserId, me.GetProperty("userId").GetInt64());
        Assert.Equal(cook.OwnerTelegramId, me.GetProperty("telegramUserId").GetInt64());
        Assert.Equal(["customer", "cook"], RolesOf(me));
        Assert.Equal(cook.CookId, me.GetProperty("cookId").GetInt64());
        Assert.Equal(cook.BotId, me.GetProperty("botId").GetInt64());
    }

    [Fact]
    public async Task Me_WithACookTokenOfSomeoneWhoDoesNotOwnTheCook_Gets401CookOwnerChanged()
    {
        using var client = fixture.CreateClient(TestTokens.Sign(TestTokens.MiniAppClaims("customer", "cook")));

        using var response = await client.GetAsync("/api/me", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("cook_owner_changed", body.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Me_WithMiniAppToken_ReturnsClaims()
    {
        // An id nobody has: one of another test may be somebody whose data that test erased (401 session_ended).
        var issued = Issuer.IssueMiniApp(userId: 900_000_301, telegramUserId: 7001, cookId: 31, botId: 41, roles: [Roles.Customer]);
        using var client = fixture.CreateClient(issued.Token);

        using var response = await client.GetAsync("/api/me", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var me = body.RootElement;
        Assert.Equal(900_000_301, me.GetProperty("userId").GetInt64());
        Assert.Equal(7001, me.GetProperty("telegramUserId").GetInt64());
        Assert.Equal(["customer"], RolesOf(me));
        Assert.Equal(31, me.GetProperty("cookId").GetInt64());
        Assert.Equal(41, me.GetProperty("botId").GetInt64());
    }

    [Fact]
    public async Task Me_WithAdminToken_ReturnsRoleWithoutCook()
    {
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Support);
        var issued = Issuer.IssueAdmin(admin.UserId, admin.TelegramId, Roles.Support);
        using var client = fixture.CreateClient(issued.Token);

        using var response = await client.GetAsync("/api/me", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var me = body.RootElement;
        Assert.Equal(admin.UserId, me.GetProperty("userId").GetInt64());
        Assert.Equal(admin.TelegramId, me.GetProperty("telegramUserId").GetInt64());
        Assert.Equal(["support"], RolesOf(me));
        Assert.Equal(JsonValueKind.Null, me.GetProperty("cookId").ValueKind);
        Assert.Equal(JsonValueKind.Null, me.GetProperty("botId").ValueKind);
    }

    [Fact]
    public void MiniAppToken_Lifetime_Is12Hours()
    {
        // Sub-second part on purpose: ExpiresAt must match the whole-second exp claim.
        var now = new DateTimeOffset(2026, 12, 3, 9, 15, 30, 250, TimeSpan.Zero);
        var issuer = new JwtIssuer(fixture.Services.GetRequiredService<IOptions<AuthOptions>>(), new FixedTimeProvider(now));

        var issued = issuer.IssueMiniApp(userId: 303, telegramUserId: 7003, cookId: 33, botId: 43, roles: ["customer"]);

        var token = new JsonWebToken(issued.Token);
        var iat = token.GetPayloadValue<long>("iat");
        var exp = token.GetPayloadValue<long>("exp");
        Assert.Equal(now.ToUnixTimeSeconds(), iat);
        Assert.Equal(43200, exp - iat);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(exp), issued.ExpiresAt);
        Assert.Equal(["miniapp"], token.Audiences);
        Assert.Equal("preppa", token.Issuer);
    }

    [Fact]
    public void AdminToken_Lifetime_Is8Hours()
    {
        var now = new DateTimeOffset(2026, 12, 3, 9, 15, 30, 250, TimeSpan.Zero);
        var issuer = new JwtIssuer(fixture.Services.GetRequiredService<IOptions<AuthOptions>>(), new FixedTimeProvider(now));

        var issued = issuer.IssueAdmin(userId: 304, telegramUserId: 7004, role: "owner");

        var token = new JsonWebToken(issued.Token);
        var iat = token.GetPayloadValue<long>("iat");
        var exp = token.GetPayloadValue<long>("exp");
        Assert.Equal(now.ToUnixTimeSeconds(), iat);
        Assert.Equal(28800, exp - iat);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(exp), issued.ExpiresAt);
        Assert.Equal(["admin"], token.Audiences);
        Assert.Equal("preppa", token.Issuer);
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("support")]
    public void IssueMiniApp_WithAdminRole_Throws(string role)
    {
        Assert.Throws<ArgumentException>(() => Issuer.IssueMiniApp(1, 2, 3, 4, ["customer", role]));
    }

    [Theory]
    [InlineData("customer")]
    [InlineData("cook")]
    [InlineData("")]
    public void IssueAdmin_WithoutAdminRole_Throws(string role)
    {
        Assert.Throws<ArgumentException>(() => Issuer.IssueAdmin(1, 2, role));
    }

    [Fact]
    public async Task Health_StaysAnonymous()
    {
        using var client = fixture.CreateClient();

        using var live = await client.GetAsync("/health", Ct);
        using var ready = await client.GetAsync("/health/ready", Ct);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    [Theory]
    [InlineData("c2hvcnQtand0LWtleS1vbmx5LTMxLWJ5dGVzLWxvbg==")] // 31 bytes
    [InlineData("not base64!")]
    [InlineData("")]
    public async Task Startup_Fails_WhenJwtSigningKeyIsShorterThan32Bytes(string key)
    {
        await using var factory = new ApiFactory(
            UnreachablePostgres.ConnectionString(),
            new Dictionary<string, string?> { ["Auth:JwtSigningKey"] = key });

        var exception = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Equal(["Auth:JwtSigningKey must be base64 of at least 32 bytes."], exception.Failures);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("123456789", 123456789L)]
    public async Task BootstrapOwnerTelegramId_BindsEmptyValueToNull(string value, long? expected)
    {
        // docker-compose passes an unset OWNER_TELEGRAM_ID as an empty string.
        await using var factory = new ApiFactory(
            UnreachablePostgres.ConnectionString(),
            new Dictionary<string, string?> { ["Auth:BootstrapOwnerTelegramId"] = value });

        var options = factory.Services.GetRequiredService<IOptions<AuthOptions>>().Value;

        Assert.Equal(expected, options.BootstrapOwnerTelegramId);
    }

    private static string?[] RolesOf(JsonElement me) =>
        me.GetProperty("roles").EnumerateArray().Select(role => role.GetString()).ToArray();

    /// <summary>401 with a generic ProblemDetails body: the reason (expired, bad signature...) is not disclosed.</summary>
    private static async Task AssertUnauthorizedWithoutReasonAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var challenge = Assert.Single(response.Headers.WwwAuthenticate);
        Assert.Equal(new AuthenticationHeaderValue("Bearer"), challenge);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(401, body.RootElement.GetProperty("status").GetInt32());
        Assert.False(body.RootElement.TryGetProperty("detail", out _));
    }
}
