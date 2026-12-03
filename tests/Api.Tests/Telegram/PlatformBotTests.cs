using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Tests.Shared;
using static Oshpazim.Api.Tests.Telegram.TelegramUpdates;

namespace Oshpazim.Api.Tests.Telegram;

public sealed record RegisteredCook(long CookId, long OwnerUserId, long OwnerTelegramId);

/// <summary>SPEC "Buyruqlar" (platform <c>/start</c> with <c>c_</c>, <c>i_</c>, <c>src_</c>), "Oshpaz botini yaratish" step 2.</summary>
public sealed class PlatformBotTests(ApiPostgresFixture fixture)
{
    private const string PlatformUsername = "bot123456789_bot";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakeTelegramApi Api => fixture.Factory.Telegram;

    /// <summary>Registers a cook the way a person does: <c>/start</c>, then the "register" button.</summary>
    internal static async Task<RegisteredCook> RegisterCookAsync(ApiFactory factory, JsonObject user, string payload = "")
    {
        using var client = factory.CreateClient();
        var platformId = PlatformBotId(factory.Services);
        var secret = PlatformSecret(factory.Services);
        var start = payload.Length == 0 ? "/start" : "/start " + payload;
        (await PostAsync(client, platformId, secret, Text(user, start), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var source = payload.StartsWith("src_", StringComparison.Ordinal) ? payload[4..] : "";
        (await PostAsync(client, platformId, secret, Callback(user, "reg:" + source), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var telegramId = user["id"]!.GetValue<long>();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var cook = await (
                from candidate in db.Cooks.IgnoreQueryFilters()
                join owner in db.Users.IgnoreQueryFilters() on candidate.OwnerUserId equals owner.Id
                where owner.TelegramUserId == telegramId
                select new RegisteredCook(candidate.Id, owner.Id, telegramId))
            .SingleAsync(TestContext.Current.CancellationToken);
        return cook;
    }

    [Fact]
    public async Task StartFromLanding_ThenRegister_CreatesTrialCookWithLandingSource()
    {
        var telegramId = ApiSeed.NextTelegramId();
        var user = User(telegramId, "Malika", "Opa");
        using var client = fixture.CreateClient();

        (await PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), Text(user, "/start src_landing"), Ct))
            .EnsureSuccessStatusCode();

        var welcome = Assert.Single(MessagesTo(telegramId));
        Assert.Equal("reg:landing", Button(welcome)["callback_data"]!.GetValue<string>());

        var before = DateTimeOffset.UtcNow;
        var cook = await RegisterCookAsync(fixture.Factory, user, "src_landing");

        var row = await CookAsync(cook.CookId);
        Assert.Equal("landing", row.Source);
        Assert.Equal(CookStatus.Trial, row.Status);
        Assert.Equal("Malika Opa", row.DisplayName);
        Assert.InRange(row.TrialEndsAt!.Value, before.AddDays(14).AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(14).AddMinutes(1));
        Assert.Equal($"malika_opa_{cook.CookId}_bot", row.RequestedBotUsername);
        Assert.Equal(1, await EventCountAsync(cook.CookId, EventType.CookRegistered));

        var registered = MessagesTo(telegramId).Last();
        Assert.Contains("Tabriklaymiz, Malika Opa", registered.Field("text"), StringComparison.Ordinal);
        Assert.Equal(
            $"https://t.me/newbot/{PlatformUsername}/malika_opa_{cook.CookId}_bot?name=Malika%20Opa",
            Button(registered)["url"]!.GetValue<string>());
    }

    [Fact]
    public async Task RegisterTappedTwiceAtOnce_CreatesOneCook()
    {
        var telegramId = ApiSeed.NextTelegramId();
        var user = User(telegramId);
        using var client = fixture.CreateClient();
        var platformId = PlatformBotId(fixture.Services);
        var secret = PlatformSecret(fixture.Services);

        var responses = await Task.WhenAll(
            PostAsync(client, platformId, secret, Callback(user, "reg:"), Ct),
            PostAsync(client, platformId, secret, Callback(user, "reg:"), Ct));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var cooks = await (
                from cook in db.Cooks.IgnoreQueryFilters()
                join owner in db.Users.IgnoreQueryFilters() on cook.OwnerUserId equals owner.Id
                where owner.TelegramUserId == telegramId
                select cook.Id)
            .CountAsync(Ct);
        Assert.Equal(1, cooks);
        Assert.Contains(MessagesTo(telegramId), message => message.Field("text")!.StartsWith("Siz ro'yxatdan o'tgansiz", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NewCook_IsAnnouncedToOwnersWithTheCreateBotLink()
    {
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var cook = await RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Shoira"), "src_olx");

        var alert = MessagesTo(owner.TelegramId).Single(message => message.Field("text")!.Contains("Shoira", StringComparison.Ordinal));
        Assert.Contains("manba: olx", alert.Field("text"), StringComparison.Ordinal);
        Assert.Equal($"https://t.me/newbot/{PlatformUsername}/shoira_{cook.CookId}_bot?name=Shoira", Button(alert)["url"]!.GetValue<string>());
    }

    [Fact]
    public async Task CookInvite_RegistersWithInviteSource_AndWorksOnce()
    {
        var token = await SeedInviteAsync(InviteType.Cook, TimeSpan.FromDays(1));
        var first = User(ApiSeed.NextTelegramId());
        var second = User(ApiSeed.NextTelegramId());
        using var client = fixture.CreateClient();

        (await PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), Text(first, "/start c_" + token), Ct))
            .EnsureSuccessStatusCode();
        (await PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), Text(second, "/start c_" + token), Ct))
            .EnsureSuccessStatusCode();

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var firstUserId = await db.Users.IgnoreQueryFilters().Where(u => u.TelegramUserId == first["id"]!.GetValue<long>()).Select(u => u.Id).SingleAsync(Ct);
        var cook = await db.Cooks.IgnoreQueryFilters().SingleAsync(c => c.OwnerUserId == firstUserId, Ct);
        Assert.Equal("invite", cook.Source);
        var invite = await db.Invites.SingleAsync(i => i.Token == token, Ct);
        Assert.Equal(firstUserId, invite.UsedBy);
        Assert.NotNull(invite.UsedAt);

        Assert.Contains("yaroqsiz", MessagesTo(second["id"]!.GetValue<long>()).Single().Field("text"), StringComparison.Ordinal);
        Assert.False(await db.Users.IgnoreQueryFilters()
            .Where(u => u.TelegramUserId == second["id"]!.GetValue<long>())
            .AnyAsync(u => u.OwnedCooks.Any(), Ct));
    }

    [Theory]
    [InlineData(InviteType.Cook, -1)]
    [InlineData(InviteType.Admin, 1)]
    public async Task CookInvite_ExpiredOrOfAnotherType_IsRejected(InviteType type, int daysLeft)
    {
        var token = await SeedInviteAsync(type, TimeSpan.FromDays(daysLeft));
        var user = User(ApiSeed.NextTelegramId());
        using var client = fixture.CreateClient();

        (await PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), Text(user, "/start c_" + token), Ct))
            .EnsureSuccessStatusCode();

        Assert.Contains("yaroqsiz", MessagesTo(user["id"]!.GetValue<long>()).Single().Field("text"), StringComparison.Ordinal);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        Assert.Null((await db.Invites.SingleAsync(i => i.Token == token, Ct)).UsedAt);
    }

    [Fact]
    public async Task AdminInvite_AddsASupportAdmin()
    {
        var token = await SeedInviteAsync(InviteType.Admin, TimeSpan.FromDays(1));
        var telegramId = ApiSeed.NextTelegramId();
        using var client = fixture.CreateClient();

        (await PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), Text(User(telegramId), "/start i_" + token), Ct))
            .EnsureSuccessStatusCode();

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var role = await (
                from admin in db.AdminUsers
                join user in db.Users.IgnoreQueryFilters() on admin.UserId equals user.Id
                where user.TelegramUserId == telegramId
                select admin.Role)
            .SingleAsync(Ct);
        Assert.Equal(AdminRole.Support, role);
        Assert.Contains("support", MessagesTo(telegramId).Single().Field("text"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Help_AnswersInTheUsersLanguage()
    {
        var telegramId = ApiSeed.NextTelegramId();
        using var client = fixture.CreateClient();

        (await PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), Text(User(telegramId, languageCode: "ru"), "/help"), Ct))
            .EnsureSuccessStatusCode();

        Assert.StartsWith("Oshpazim: платформа", MessagesTo(telegramId).Single().Field("text"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartByACookWithABot_OffersAddingItToAGroup()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var username = await BotUsernameAsync(cook.BotId);
        using var client = fixture.CreateClient();

        (await PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), Text(User(cook.OwnerTelegramId), "/start"), Ct))
            .EnsureSuccessStatusCode();

        var message = MessagesTo(cook.OwnerTelegramId).Single();
        Assert.Contains("@" + username, message.Field("text"), StringComparison.Ordinal);
        Assert.Equal($"https://t.me/{username}?startgroup=oshpazim", Button(message)["url"]!.GetValue<string>());
    }

    [Fact]
    public async Task OwnerCreatesInvite_GetsAPlatformBotLink()
    {
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        using var client = fixture.CreateClient(AdminToken(owner, Roles.Owner));

        using var response = await client.PostAsJsonAsync("/api/admin/invites", new { type = "cook" }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!;
        var link = body["link"]!.GetValue<string>();
        Assert.StartsWith($"https://t.me/{PlatformUsername}?start=c_", link, StringComparison.Ordinal);
        var token = link[(link.IndexOf("c_", StringComparison.Ordinal) + 2)..];
        Assert.Matches("^[A-Za-z0-9_-]{22}$", token);

        await using var scope = fixture.Services.CreateAsyncScope();
        var invite = await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Invites.SingleAsync(i => i.Token == token, Ct);
        Assert.Equal(InviteType.Cook, invite.Type);
        Assert.Equal(owner.UserId, invite.CreatedBy);
    }

    [Fact]
    public async Task SupportCreatesInvite_Gets403()
    {
        var support = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Support);
        using var client = fixture.CreateClient(AdminToken(support, Roles.Support));

        using var response = await client.PostAsJsonAsync("/api/admin/invites", new { type = "cook" }, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task InviteWithoutType_Gets400()
    {
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        using var client = fixture.CreateClient(AdminToken(owner, Roles.Owner));

        using var response = await client.PostAsJsonAsync("/api/admin/invites", new { }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private string AdminToken(SeededAdmin admin, string role) =>
        fixture.Services.GetRequiredService<JwtIssuer>().IssueAdmin(admin.UserId, admin.TelegramId, role).Token;

    private IReadOnlyList<TelegramCall> MessagesTo(long telegramId) =>
        [.. Api.CallsTo(PlatformBotId(fixture.Services), "sendMessage")
            .Where(call => call.Field("chat_id") == telegramId.ToString(System.Globalization.CultureInfo.InvariantCulture))];

    private static JsonNode Button(TelegramCall message) => message.Json("reply_markup")!["inline_keyboard"]![0]![0]!;

    private async Task<Cook> CookAsync(long cookId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Cooks.IgnoreQueryFilters().SingleAsync(c => c.Id == cookId, Ct);
    }

    private async Task<string> BotUsernameAsync(long botId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().CookBots.IgnoreQueryFilters()
            .Where(bot => bot.BotId == botId).Select(bot => bot.Username).SingleAsync(Ct);
    }

    private async Task<int> EventCountAsync(long cookId, EventType type)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Events.IgnoreQueryFilters()
            .CountAsync(e => e.CookId == cookId && e.Type == type, Ct);
    }

    private async Task<string> SeedInviteAsync(InviteType type, TimeSpan lifetime)
    {
        var creator = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var token = Guid.NewGuid().ToString("N")[..22];
        db.Invites.Add(new Invite { Type = type, Token = token, CreatedBy = creator.UserId, ExpiresAt = DateTimeOffset.UtcNow + lifetime });
        await db.SaveChangesAsync(Ct);
        return token;
    }
}
