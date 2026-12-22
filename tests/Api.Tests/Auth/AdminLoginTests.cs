using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Npgsql;
using Preppa.Api.Auth;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Tests.Shared;

namespace Preppa.Api.Tests.Auth;

public sealed class AdminLoginTests(ApiPostgresFixture fixture)
{
    private const string Url = "/api/auth/admin";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ForgedWidgetHash_Returns401()
    {
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var widget = Widget(admin.TelegramId);
        widget["hash"] = new string('0', 64);

        using var response = await PostAsync(fixture.CreateClient(), widget);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task WidgetSignedWithCookBotToken_Returns401()
    {
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);

        using var response = await PostAsync(fixture.CreateClient(), Widget(admin.TelegramId, botToken: cook.BotToken));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(0, HttpStatusCode.OK)]
    [InlineData(1, HttpStatusCode.Unauthorized)]
    public async Task WidgetAuthDate_AcceptedUpToExactly10Minutes(int secondsOver10Minutes, HttpStatusCode expected)
    {
        // The server's clock is stopped on a whole second, so the age is exact.
        var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        await using var factory = new ApiFactory(fixture.ConnectionString, null, builder => builder.ConfigureTestServices(
            services => services.AddSingleton<TimeProvider>(new FixedTimeProvider(now))));
        var admin = await ApiSeed.SeedAdminAsync(factory.Services, AdminRole.Owner);
        var authDate = now - TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(secondsOver10Minutes);

        using var response = await PostAsync(factory.CreateClient(), Widget(admin.TelegramId, authDate: authDate));

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task ValidWidget_NotAdmin_Returns403()
    {
        using var response = await PostAsync(fixture.CreateClient(), Widget(ApiSeed.NextTelegramId()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Support_GetsSupportToken()
    {
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Support);

        var body = await ReadAsync(await PostAsync(fixture.CreateClient(), Widget(admin.TelegramId)));

        Assert.Equal("support", body.Role);
        Assert.Equal(admin.UserId, body.UserId);
        var token = new JsonWebToken(body.Token);
        Assert.Equal(["admin"], token.Audiences);
        Assert.Equal("support", token.GetPayloadValue<string>("role"));
        Assert.Equal(8 * 3600, token.GetPayloadValue<long>("exp") - token.GetPayloadValue<long>("iat"));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(token.GetPayloadValue<long>("exp")), body.ExpiresAt);

        using var me = await fixture.CreateClient(body.Token).GetAsync("/api/me", Ct);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task Owner_GetsOwnerToken()
    {
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);

        var body = await ReadAsync(await PostAsync(fixture.CreateClient(), Widget(admin.TelegramId)));

        Assert.Equal("owner", body.Role);
        Assert.Equal(admin.UserId, body.UserId);
        Assert.Equal("owner", new JsonWebToken(body.Token).GetPayloadValue<string>("role"));
    }

    [Theory]
    [InlineData("[1,2]")]
    [InlineData("")]
    [InlineData("""{"id":1,"photo":{"a":1}}""")]
    [InlineData("""{"id":1,"flag":true}""")]
    [InlineData("""{"id":1,"none":null}""")]
    [InlineData("""{"id":1,"first_name":"\uDC00"}""")]
    [InlineData("""{"id":1,"\uDC00":"x"}""")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task NonObjectOrNonScalarBody_Returns400(string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await fixture.CreateClient().PostAsync(Url, content, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>All seven documented fields, as the widget's callback gives them.</summary>
    [Fact]
    public async Task WidgetWithEveryDocumentedField_SignsIn()
    {
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var fields = WidgetFields(admin.TelegramId, username: "boss");
        fields["last_name"] = "O'g'li \"Aka\"";
        fields["photo_url"] = "https://t.me/i/userpic/320/a+b.jpg";

        var body = await ReadAsync(await PostAsync(fixture.CreateClient(), AsTheBrowserPosts(fields)));

        Assert.Equal(admin.UserId, body.UserId);
    }

    /// <summary>
    /// Signed by the right bot for a real admin, but not what the widget sends: refused as malformed (400), so no
    /// signature is computed for it (that would be 200 or 401).
    /// </summary>
    [Theory]
    [InlineData("lang", "uz")]
    [InlineData("auth_token", "1")]
    [InlineData("ID", "1")]
    [InlineData("", "x")]
    public async Task WidgetWithAnUndocumentedField_Returns400(string field, string value)
    {
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var fields = WidgetFields(admin.TelegramId);
        fields[field] = value;

        using var response = await PostAsync(fixture.CreateClient(), AsTheBrowserPosts(fields));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>The JSON text of one field replaced; the signature stays right for the text Telegram signs.</summary>
    [Theory]
    [InlineData("id", "\"{0}\"")]
    [InlineData("auth_date", "\"{0}\"")]
    [InlineData("id", "{0}.0")]
    [InlineData("id", "{0}e0")]
    [InlineData("id", "-{0}")]
    [InlineData("first_name", "{0}")]
    [InlineData("first_name", "[{0}]")]
    [InlineData("username", "null")]
    [InlineData("username", "true")]
    public async Task WidgetFieldOfTheWrongType_Returns400(string field, string json)
    {
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var fields = WidgetFields(admin.TelegramId, firstName: "77");
        var value = json.Replace("{0}", fields.GetValueOrDefault(field, ""), StringComparison.Ordinal);
        fields[field] = value.Trim('"');
        var signed = AsTheBrowserPosts(fields);
        signed.Remove(field);

        using var response = await PostRawAsync(ToJson(signed, $"\"{field}\":{value}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("id", "\"id\":{0}")]
    [InlineData("id", "\"\\u0069d\":{0}")]
    [InlineData("first_name", "\"first_name\":\"{0}\"")]
    public async Task WidgetWithAFieldTwice_Returns400(string field, string again)
    {
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var fields = WidgetFields(admin.TelegramId);

        using var response = await PostRawAsync(
            ToJson(AsTheBrowserPosts(fields), again.Replace("{0}", fields[field], StringComparison.Ordinal)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>A line feed separates the signed fields, so a value with one could be read as two fields.</summary>
    [Fact]
    public async Task WidgetFieldWithALineFeed_Returns400()
    {
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var fields = WidgetFields(admin.TelegramId, firstName: "A\nid=1");

        using var response = await PostAsync(fixture.CreateClient(), AsTheBrowserPosts(fields));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task RemovedAdmin_TokenStopsWorking()
    {
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Support);
        var body = await ReadAsync(await PostAsync(fixture.CreateClient(), Widget(admin.TelegramId)));
        using var client = fixture.CreateClient(body.Token);
        using (var before = await client.GetAsync("/api/me", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        }

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
            await db.AdminUsers.Where(a => a.UserId == admin.UserId).ExecuteDeleteAsync(Ct);
        }

        using var after = await client.GetAsync("/api/me", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    [Fact]
    public async Task DemotedOwner_TokenStopsWorking()
    {
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var body = await ReadAsync(await PostAsync(fixture.CreateClient(), Widget(admin.TelegramId)));
        using var client = fixture.CreateClient(body.Token);
        using (var before = await client.GetAsync("/api/me", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        }

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
            await db.AdminUsers.Where(a => a.UserId == admin.UserId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Role, AdminRole.Support), Ct);
        }

        using var after = await client.GetAsync("/api/me", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    [Fact]
    public async Task MiniAppToken_IsNotCheckedAgainstAdminUsers()
    {
        var issued = fixture.Services.GetRequiredService<JwtIssuer>()
            .IssueMiniApp(userId: 999_001, telegramUserId: 1, cookId: 1, botId: 1, roles: [Roles.Customer]);
        using var client = fixture.CreateClient(issued.Token);

        using var response = await client.GetAsync("/api/me", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task BootstrapOwner_CreatedWhenNoOwnerExists()
    {
        await using var factory = await BootstrapFactoryAsync(bootstrapId: 424242);
        using var client = factory.CreateClient();

        var body = await ReadAsync(await PostAsync(client, Widget(424242, firstName: "Boss", username: "boss")));

        Assert.Equal("owner", body.Role);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var admin = await db.AdminUsers.SingleAsync(Ct);
        Assert.Equal(AdminRole.Owner, admin.Role);
        var adminUser = await db.Users.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(u => u.Id == admin.UserId, Ct);
        Assert.Equal(424242, adminUser.TelegramUserId);
        Assert.Equal(admin.UserId, body.UserId);

        var audit = await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(Ct);
        Assert.Equal(AuditActorType.System, audit.ActorType);
        Assert.Equal("admin.bootstrap_owner", audit.Action);
        Assert.Null(audit.ActorUserId);
        Assert.Null(audit.CookId);
        Assert.Equal("admin_users", audit.Entity);
        Assert.Equal(admin.Id.ToString(CultureInfo.InvariantCulture), audit.EntityId);

        // A second login finds the owner and does not bootstrap again.
        var again = await ReadAsync(await PostAsync(client, Widget(424242)));
        Assert.Equal(body.UserId, again.UserId);
        Assert.Equal(1, await db.AdminUsers.CountAsync(Ct));
        Assert.Equal(1, await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).CountAsync(Ct));
    }

    [Fact]
    public async Task BootstrapOwner_IgnoredWhenOwnerExists()
    {
        await using var factory = await BootstrapFactoryAsync(bootstrapId: 424243);
        await ApiSeed.SeedAdminAsync(factory.Services, AdminRole.Owner);
        using var client = factory.CreateClient();

        using var response = await PostAsync(client, Widget(424243));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        Assert.Equal(1, await db.AdminUsers.CountAsync(Ct));
        Assert.Equal(0, await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).CountAsync(Ct));
    }

    [Fact]
    public async Task BootstrapOwner_ConcurrentLogins_CreateOneOwner()
    {
        await using var factory = await BootstrapFactoryAsync(bootstrapId: 424244);
        using var client = factory.CreateClient();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => PostAsync(client, Widget(424244))));

        foreach (var response in responses)
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        Assert.Equal(1, await db.AdminUsers.CountAsync(Ct));
        Assert.Equal(1, await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).CountAsync(Ct));
    }

    [Fact]
    public async Task BootstrapOwner_OtherTelegramId_Returns403()
    {
        await using var factory = await BootstrapFactoryAsync(bootstrapId: 424245);
        using var client = factory.CreateClient();

        using var response = await PostAsync(client, Widget(424246));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        Assert.Equal(0, await db.AdminUsers.CountAsync(Ct));
    }

    /// <summary>The widget as the browser posts it: id and auth_date are JSON numbers, the rest strings.</summary>
    private static Dictionary<string, object> Widget(
        long telegramId,
        string? botToken = null,
        DateTimeOffset? authDate = null,
        string firstName = "Admin",
        string? username = null) =>
        AsTheBrowserPosts(WidgetFields(telegramId, authDate, firstName, username), botToken);

    private static Dictionary<string, string> WidgetFields(
        long telegramId,
        DateTimeOffset? authDate = null,
        string firstName = "Admin",
        string? username = null)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["id"] = telegramId.ToString(CultureInfo.InvariantCulture),
            ["first_name"] = firstName,
            ["auth_date"] = (authDate ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        };
        if (username is not null)
        {
            fields["username"] = username;
        }

        return fields;
    }

    private static Dictionary<string, object> AsTheBrowserPosts(Dictionary<string, string> fields, string? botToken = null)
    {
        var body = new Dictionary<string, object>();
        foreach (var (key, value) in TelegramSigner.SignLoginWidget(botToken ?? TestSettings.TelegramPlatformBotToken, fields))
        {
            body[key] = key is "id" or "auth_date" && long.TryParse(value, CultureInfo.InvariantCulture, out var number) ? number : value;
        }

        return body;
    }

    /// <summary>The widget's object with one more member written by hand (what a serializer would never produce).</summary>
    private static string ToJson(Dictionary<string, object> widget, string member) =>
        $"{JsonSerializer.Serialize(widget)[..^1]},{member}}}";

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, Dictionary<string, object> widget) =>
        client.PostAsJsonAsync(Url, widget, Ct);

    private async Task<HttpResponseMessage> PostRawAsync(string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        return await fixture.CreateClient().PostAsync(Url, content, Ct);
    }

    private static async Task<AdminLoginResponse> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<AdminLoginResponse>(Ct))!;
        }
    }

    /// <summary>A host on its own empty database (the shared one already holds owners) with a bootstrap id set.</summary>
    private async Task<ApiFactory> BootstrapFactoryAsync(long bootstrapId)
    {
        var database = "bootstrap_" + Guid.NewGuid().ToString("N");
        await using (var connection = new NpgsqlConnection(fixture.ConnectionString))
        {
            await connection.OpenAsync(Ct);
            await using var create = new NpgsqlCommand($"CREATE DATABASE {database}", connection);
            await create.ExecuteNonQueryAsync(Ct);
        }

        var connectionString = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = database }.ConnectionString;
        var factory = new ApiFactory(connectionString, new Dictionary<string, string?>
        {
            ["Database:ApplyMigrationsOnStartup"] = "true",
            ["Auth:BootstrapOwnerTelegramId"] = bootstrapId.ToString(CultureInfo.InvariantCulture),
        });
        _ = factory.Services;
        return factory;
    }
}
