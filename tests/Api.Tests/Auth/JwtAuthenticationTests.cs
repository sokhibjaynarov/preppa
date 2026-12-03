using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Users;
using AspNetCoreCorsOptions = Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions;

namespace Oshpazim.Api.Tests.Auth;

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
        using var client = fixture.CreateClient(TestTokens.Sign(TestTokens.MiniAppClaims("customer", "cook")));

        using var response = await client.GetAsync("/api/me", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var me = body.RootElement;
        Assert.Equal(TestTokens.UserId, me.GetProperty("userId").GetInt64());
        Assert.Equal(TestTokens.TelegramUserId, me.GetProperty("telegramUserId").GetInt64());
        Assert.Equal(["customer", "cook"], RolesOf(me));
        Assert.Equal(TestTokens.CookId, me.GetProperty("cookId").GetInt64());
        Assert.Equal(TestTokens.BotId, me.GetProperty("botId").GetInt64());
    }

    [Fact]
    public async Task Me_WithMiniAppToken_ReturnsClaims()
    {
        var issued = Issuer.IssueMiniApp(userId: 301, telegramUserId: 7001, cookId: 31, botId: 41, roles: [Roles.Customer]);
        using var client = fixture.CreateClient(issued.Token);

        using var response = await client.GetAsync("/api/me", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var me = body.RootElement;
        Assert.Equal(301, me.GetProperty("userId").GetInt64());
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
        Assert.Equal("oshpazim", token.Issuer);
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
        Assert.Equal("oshpazim", token.Issuer);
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

    [Fact]
    public async Task Cors_AllowsConfiguredOriginOnly()
    {
        const string allowedOrigin = "https://app.oshpazim.example";
        await using var factory = new ApiFactory(
            UnreachablePostgres.ConnectionString(),
            new Dictionary<string, string?>
            {
                ["Cors:AllowedOrigins:0"] = allowedOrigin,

                // docker-compose passes an unset origin as an empty string: it must be ignored.
                ["Cors:AllowedOrigins:1"] = "",
            });
        using var client = factory.CreateClient();

        using var allowed = await client.SendAsync(Preflight(allowedOrigin), Ct);
        using var other = await client.SendAsync(Preflight("https://evil.example"), Ct);
        using var actual = await client.SendAsync(
            new HttpRequestMessage(HttpMethod.Get, "/api/me") { Headers = { { "Origin", allowedOrigin } } },
            Ct);

        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
        Assert.Equal([allowedOrigin], allowed.Headers.GetValues("Access-Control-Allow-Origin"));
        Assert.False(other.Headers.Contains("Access-Control-Allow-Origin"));

        // The browser can read a 401 from the allowed origin (and so knows to sign in again).
        Assert.Equal(HttpStatusCode.Unauthorized, actual.StatusCode);
        Assert.Equal([allowedOrigin], actual.Headers.GetValues("Access-Control-Allow-Origin"));

        var corsOptions = factory.Services.GetRequiredService<IOptions<AspNetCoreCorsOptions>>().Value;
        var policy = corsOptions.GetPolicy(corsOptions.DefaultPolicyName);
        Assert.NotNull(policy);
        Assert.Equal([allowedOrigin], policy.Origins);
        Assert.False(policy.SupportsCredentials);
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

    private static HttpRequestMessage Preflight(string origin) =>
        new(HttpMethod.Options, "/api/me")
        {
            Headers =
            {
                { "Origin", origin },
                { "Access-Control-Request-Method", "GET" },
                { "Access-Control-Request-Headers", "authorization" },
            },
        };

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

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
