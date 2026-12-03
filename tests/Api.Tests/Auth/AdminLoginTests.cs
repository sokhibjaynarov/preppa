using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Npgsql;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Tests.Shared;

namespace Oshpazim.Api.Tests.Auth;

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
    public async Task NonObjectOrNonScalarBody_Returns400(string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await fixture.CreateClient().PostAsync(Url, content, Ct);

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
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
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
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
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
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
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
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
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
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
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
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        Assert.Equal(0, await db.AdminUsers.CountAsync(Ct));
    }

    /// <summary>The widget as the browser posts it: id and auth_date are JSON numbers, the rest strings.</summary>
    private static Dictionary<string, object> Widget(
        long telegramId,
        string? botToken = null,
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

        var signed = TelegramSigner.SignLoginWidget(botToken ?? TestSettings.TelegramPlatformBotToken, fields);

        var body = new Dictionary<string, object>();
        foreach (var (key, value) in signed)
        {
            body[key] = key is "id" or "auth_date" ? long.Parse(value, CultureInfo.InvariantCulture) : value;
        }

        return body;
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, Dictionary<string, object> widget) =>
        client.PostAsJsonAsync(Url, widget, Ct);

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
