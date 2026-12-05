using System.Globalization;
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

public sealed record RegisteredCook(long CookId, long OwnerUserId, long OwnerTelegramId, string SuggestedUsername);

/// <summary>
/// SPEC "Buyruqlar" (platform <c>/start</c> with <c>c_</c>, <c>i_</c>, <c>src_</c>), "Oshpaz paneli" 1 (name, phone,
/// district, photo, then "Botimni yaratish"), "Oshpaz botini yaratish" step 2.
/// </summary>
[Collection(Oshpazim.Api.Tests.Billing.BillingCollection.Name)]
public sealed class PlatformBotTests(ApiPostgresFixture fixture)
{
    internal const string PlatformUsername = "bot123456789_bot";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakeTelegramApi Api => fixture.Factory.Telegram;

    /// <summary>
    /// Registers a cook the way a person does: <c>/start</c> (with <paramref name="payload"/>), "Men oshpazman"
    /// (not for an invite), name, own phone contact, district, photo.
    /// </summary>
    internal static async Task<RegisteredCook> RegisterCookAsync(
        ApiFactory factory, JsonObject user, string payload = "", string? name = null, string? phone = null)
    {
        using var client = factory.CreateClient();
        var telegramId = user["id"]!.GetValue<long>();
        async Task DeliverAsync(JsonObject update) =>
            (await PostAsync(client, PlatformBotId(factory.Services), PlatformSecret(factory.Services), update, TestContext.Current.CancellationToken))
                .EnsureSuccessStatusCode();

        await DeliverAsync(Text(user, payload.Length == 0 ? "/start" : "/start " + payload));
        if (!payload.StartsWith("c_", StringComparison.Ordinal))
        {
            var source = payload.StartsWith("src_", StringComparison.Ordinal) ? payload[4..] : "";
            await DeliverAsync(Callback(user, "reg:" + source));
        }

        await DeliverAsync(Text(user, name ?? user["first_name"]!.GetValue<string>()));
        await DeliverAsync(Contact(user, telegramId, (phone ?? ApiSeed.NextPhone()).TrimStart('+')));
        await DeliverAsync(Text(user, "Chilonzor"));
        await DeliverAsync(Photo(user));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var cook = await (
                from candidate in db.Cooks.IgnoreQueryFilters()
                join owner in db.Users.IgnoreQueryFilters() on candidate.OwnerUserId equals owner.Id
                where owner.TelegramUserId == telegramId
                select new { candidate.Id, OwnerId = owner.Id })
            .SingleAsync(TestContext.Current.CancellationToken);
        var username = await db.BotCreationRequests.IgnoreQueryFilters()
            .Where(request => request.CookId == cook.Id)
            .OrderByDescending(request => request.Id)
            .Select(request => request.SuggestedUsername)
            .FirstAsync(TestContext.Current.CancellationToken);
        return new RegisteredCook(cook.Id, cook.OwnerId, telegramId, username);
    }

    [Fact]
    public async Task Registration_AsksNamePhoneDistrictAndPhoto_ThenOffersCreateMyBot()
    {
        var telegramId = ApiSeed.NextTelegramId();
        var user = User(telegramId, "Malika");
        var phone = ApiSeed.NextPhone();
        using var client = fixture.CreateClient();

        await DeliverAsync(client, Text(user, "/start src_landing"));
        Assert.Equal("reg:landing", Button(Assert.Single(await MessagesAsync(telegramId)))["callback_data"]!.GetValue<string>());
        Assert.Equal("Men oshpazman", Button((await MessagesAsync(telegramId))[0])["text"]!.GetValue<string>());

        await DeliverAsync(client, Callback(user, "reg:landing"));
        Assert.StartsWith("Ismingiz", (await MessagesAsync(telegramId))[^1].Field("text"), StringComparison.Ordinal);

        await DeliverAsync(client, Text(user, "Malika opa oshxonasi"));
        var askPhone = (await MessagesAsync(telegramId))[^1];
        Assert.StartsWith("Telefon raqamingizni", askPhone.Field("text"), StringComparison.Ordinal);
        Assert.True(askPhone.Json("reply_markup")!["keyboard"]![0]![0]!["request_contact"]!.GetValue<bool>());

        await DeliverAsync(client, Contact(user, telegramId, phone.TrimStart('+')));
        var askDistrict = (await MessagesAsync(telegramId))[^1];
        Assert.StartsWith("Qaysi tumandan", askDistrict.Field("text"), StringComparison.Ordinal);
        Assert.True(askDistrict.Json("reply_markup")!["remove_keyboard"]!.GetValue<bool>());

        await DeliverAsync(client, Text(user, "Yunusobod"));
        Assert.StartsWith("Oshxonangiz yoki", (await MessagesAsync(telegramId))[^1].Field("text"), StringComparison.Ordinal);
        Assert.Null(await FindCookAsync(telegramId));

        var before = DateTimeOffset.UtcNow;
        await DeliverAsync(client, Photo(user, "AgACAgIAAxk-big"));

        var cook = (await FindCookAsync(telegramId))!;
        Assert.Equal("Malika opa oshxonasi", cook.DisplayName);
        Assert.Equal(phone, cook.Phone);
        Assert.Equal("Yunusobod", cook.District);
        Assert.Equal("AgACAgIAAxk-big", cook.PhotoFileId);
        Assert.Equal("landing", cook.Source);
        Assert.Equal(CookStatus.Trial, cook.Status);
        Assert.InRange(cook.TrialEndsAt!.Value, before.AddDays(14).AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(14).AddMinutes(1));
        Assert.Equal(1, await EventCountAsync(cook.Id, EventType.CookRegistered));

        var registered = (await MessagesAsync(telegramId))[^1];
        Assert.StartsWith("Tabriklaymiz, Malika opa oshxonasi", registered.Field("text"), StringComparison.Ordinal);
        var link = Button(registered)["url"]!.GetValue<string>();
        Assert.Matches($"^https://t\\.me/newbot/{PlatformUsername}/malika_opa_oshxonasi_[a-z0-9]{{6}}_bot\\?name=Malika%20opa%20oshxonasi$", link);
    }

    [Theory]
    [InlineData("another person's contact")]
    [InlineData("forwarded")]
    [InlineData("typed by hand")]
    public async Task PhoneStep_AcceptsOnlyTheSendersOwnContact(string kind)
    {
        var telegramId = ApiSeed.NextTelegramId();
        var user = User(telegramId);
        using var client = fixture.CreateClient();
        await DeliverAsync(client, Callback(user, "reg:"));
        await DeliverAsync(client, Text(user, "Dilnoza"));

        var bad = kind switch
        {
            "another person's contact" => Contact(user, ApiSeed.NextTelegramId(), "998901112233"),
            "forwarded" => Contact(user, telegramId, "998901112233", forwarded: true),
            _ => Contact(user, contactUserId: null, "998901112233"),
        };
        await DeliverAsync(client, bad);

        Assert.StartsWith("Faqat o'z raqamingizni", (await MessagesAsync(telegramId))[^1].Field("text"), StringComparison.Ordinal);
        Assert.Equal(RegistrationStep.Phone, (await DraftAsync(telegramId))!.Step);

        await DeliverAsync(client, Contact(user, telegramId, "998901112233"));
        var draft = (await DraftAsync(telegramId))!;
        Assert.Equal(RegistrationStep.District, draft.Step);
        Assert.Equal("+998901112233", draft.Phone);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A name that is much longer than the sixty four characters Telegram allows for a bot")]
    public async Task NameStep_RejectsAnEmptyOrTooLongName(string name)
    {
        var telegramId = ApiSeed.NextTelegramId();
        var user = User(telegramId);
        using var client = fixture.CreateClient();
        await DeliverAsync(client, Callback(user, "reg:"));

        await DeliverAsync(client, Text(user, name));

        Assert.StartsWith("Nom 1 dan 64", (await MessagesAsync(telegramId))[^1].Field("text"), StringComparison.Ordinal);
        Assert.Equal(RegistrationStep.Name, (await DraftAsync(telegramId))!.Step);
    }

    [Fact]
    public async Task PhotoStep_AsksAgainForAnythingButAPhoto()
    {
        var telegramId = ApiSeed.NextTelegramId();
        var user = User(telegramId);
        using var client = fixture.CreateClient();
        await DeliverAsync(client, Callback(user, "reg:"));
        await DeliverAsync(client, Text(user, "Gulnora"));
        await DeliverAsync(client, Contact(user, telegramId, "998907776655"));
        await DeliverAsync(client, Text(user, "Mirobod"));

        await DeliverAsync(client, Text(user, "rasm yo'q"));

        Assert.StartsWith("Iltimos, rasm", (await MessagesAsync(telegramId))[^1].Field("text"), StringComparison.Ordinal);
        Assert.Null(await FindCookAsync(telegramId));
    }

    [Fact]
    public async Task SuggestedUsernames_HaveARandomPart_NotTheCookId()
    {
        var first = await RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Nodira"));
        var second = await RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Nodira"));

        Assert.Matches("^nodira_[a-z0-9]{6}_bot$", first.SuggestedUsername);
        Assert.Matches("^nodira_[a-z0-9]{6}_bot$", second.SuggestedUsername);
        Assert.NotEqual(first.SuggestedUsername, second.SuggestedUsername);

        // The shape is fixed (name, 6 random characters, "bot"), so the cook id can only be a whole segment of its own: the
        // name part is "nodira" and the random part is exactly 6 characters, never "_<id>_". The id's digits may still
        // occur inside the random 6 characters by chance, which says nothing about a leak.
        var segments = first.SuggestedUsername.Split('_');
        Assert.Equal(["nodira", "bot"], [segments[0], segments[^1]]);
        Assert.Equal(3, segments.Length);
        Assert.Equal(6, segments[1].Length);
        Assert.DoesNotContain("_" + first.CookId.ToString(CultureInfo.InvariantCulture) + "_", first.SuggestedUsername, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FinalStepSentTwiceAtOnce_CreatesOneCook()
    {
        var telegramId = ApiSeed.NextTelegramId();
        var user = User(telegramId);
        using var client = fixture.CreateClient();
        await DeliverAsync(client, Callback(user, "reg:"));
        await DeliverAsync(client, Text(user, "Shoira"));
        await DeliverAsync(client, Contact(user, telegramId, "998905554433"));
        await DeliverAsync(client, Text(user, "Sergeli"));

        var responses = await Task.WhenAll(
            PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), Photo(user), Ct),
            PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), Photo(user), Ct));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        Assert.Equal(1, await (
                from cook in db.Cooks.IgnoreQueryFilters()
                join owner in db.Users.IgnoreQueryFilters() on cook.OwnerUserId equals owner.Id
                where owner.TelegramUserId == telegramId
                select cook.Id)
            .CountAsync(Ct));
    }

    [Fact]
    public async Task NewCook_IsAnnouncedToOwnersWithTheirOwnCreateBotLink()
    {
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var cook = await RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Shoira"), "src_olx");

        var alert = (await MessagesAsync(owner.TelegramId)).Single(message => message.Field("text")!.Contains("Shoira", StringComparison.Ordinal));
        Assert.Contains("manba: olx", alert.Field("text"), StringComparison.Ordinal);
        Assert.Equal($"https://t.me/newbot/{PlatformUsername}/{cook.SuggestedUsername}?name=Shoira", Button(alert)["url"]!.GetValue<string>());

        // The owner's link is a pending request of its own: the owner may create the bot instead of the cook.
        await using var scope = fixture.Services.CreateAsyncScope();
        var creators = await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().BotCreationRequests.IgnoreQueryFilters()
            .Where(request => request.CookId == cook.CookId)
            .Select(request => request.CreatorTelegramId)
            .ToListAsync(Ct);
        Assert.Contains(cook.OwnerTelegramId, creators);
        Assert.Contains(owner.TelegramId, creators);
    }

    [Fact]
    public async Task CookWithoutABotStartsAgain_GetsAFreshRequestAndTheLink()
    {
        var cook = await RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Zarina"));
        await ExpireRequestsAsync(cook.CookId);
        using var client = fixture.CreateClient();

        await DeliverAsync(client, Text(User(cook.OwnerTelegramId), "/start"));

        var pending = (await MessagesAsync(cook.OwnerTelegramId))[^1];
        Assert.StartsWith("Siz ro'yxatdan o'tgansiz", pending.Field("text"), StringComparison.Ordinal);
        Assert.StartsWith($"https://t.me/newbot/{PlatformUsername}/zarina_", Button(pending)["url"]!.GetValue<string>(), StringComparison.Ordinal);
        await using var scope = fixture.Services.CreateAsyncScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().BotCreationRequests.IgnoreQueryFilters()
            .AnyAsync(request => request.CookId == cook.CookId && request.CreatorTelegramId == cook.OwnerTelegramId
                && request.ExpiresAt > DateTimeOffset.UtcNow, Ct));
    }

    [Fact]
    public async Task CookInvite_RegistersWithInviteSource_AndWorksOnce()
    {
        var token = await SeedInviteAsync(InviteType.Cook, TimeSpan.FromDays(1));
        var first = User(ApiSeed.NextTelegramId());
        var second = User(ApiSeed.NextTelegramId());

        var cook = await RegisterCookAsync(fixture.Factory, first, "c_" + token);
        using var client = fixture.CreateClient();
        await DeliverAsync(client, Text(second, "/start c_" + token));

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        Assert.Equal("invite", (await db.Cooks.IgnoreQueryFilters().SingleAsync(c => c.Id == cook.CookId, Ct)).Source);
        var invite = await db.Invites.SingleAsync(i => i.Token == token, Ct);
        Assert.Equal(cook.OwnerUserId, invite.UsedBy);
        Assert.NotNull(invite.UsedAt);
        Assert.Contains("yaroqsiz", (await MessagesAsync(second["id"]!.GetValue<long>())).Single().Field("text"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(InviteType.Cook, -1)]
    [InlineData(InviteType.Admin, 1)]
    public async Task CookInvite_ExpiredOrOfAnotherType_IsRejected(InviteType type, int daysLeft)
    {
        var token = await SeedInviteAsync(type, TimeSpan.FromDays(daysLeft));
        var user = User(ApiSeed.NextTelegramId());
        using var client = fixture.CreateClient();

        await DeliverAsync(client, Text(user, "/start c_" + token));

        Assert.Contains("yaroqsiz", (await MessagesAsync(user["id"]!.GetValue<long>())).Single().Field("text"), StringComparison.Ordinal);
        await using var scope = fixture.Services.CreateAsyncScope();
        Assert.Null((await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Invites.SingleAsync(i => i.Token == token, Ct)).UsedAt);
    }

    [Fact]
    public async Task AdminInvite_AddsASupportAdmin()
    {
        var token = await SeedInviteAsync(InviteType.Admin, TimeSpan.FromDays(1));
        var telegramId = ApiSeed.NextTelegramId();
        using var client = fixture.CreateClient();

        await DeliverAsync(client, Text(User(telegramId), "/start i_" + token));

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var role = await (
                from admin in db.AdminUsers
                join user in db.Users.IgnoreQueryFilters() on admin.UserId equals user.Id
                where user.TelegramUserId == telegramId
                select admin.Role)
            .SingleAsync(Ct);
        Assert.Equal(AdminRole.Support, role);
        Assert.Contains("support", (await MessagesAsync(telegramId)).Single().Field("text"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartByACookWithABot_OffersAddingItToAGroupWithTheCooksToken()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        using var client = fixture.CreateClient();

        await DeliverAsync(client, Text(User(cook.OwnerTelegramId), "/start"));

        var message = (await MessagesAsync(cook.OwnerTelegramId)).Single();
        Assert.Contains($"@cook_{cook.BotId}_bot", message.Field("text"), StringComparison.Ordinal);
        Assert.Equal(
            $"https://t.me/cook_{cook.BotId}_bot?startgroup=g_{await CookBotTests.ActiveGroupTokenAsync(fixture.Services, cook.CookId)}",
            Button(message)["url"]!.GetValue<string>());
    }

    [Fact]
    public async Task OwnerCreatesInvite_GetsAPlatformBotLink()
    {
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        using var client = fixture.CreateClient(AdminToken(owner, Roles.Owner));

        using var response = await client.PostAsJsonAsync("/api/admin/invites", new { type = "cook" }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var link = (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["link"]!.GetValue<string>();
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

    internal static async Task ExpireRequestsAsync(IServiceProvider services, long cookId)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().BotCreationRequests.IgnoreQueryFilters()
            .Where(request => request.CookId == cookId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(request => request.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)), TestContext.Current.CancellationToken);
    }

    private Task ExpireRequestsAsync(long cookId) => ExpireRequestsAsync(fixture.Services, cookId);

    private async Task DeliverAsync(HttpClient client, JsonObject update)
    {
        using var response = await PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), update, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private string AdminToken(SeededAdmin admin, string role) =>
        fixture.Services.GetRequiredService<JwtIssuer>().IssueAdmin(admin.UserId, admin.TelegramId, role).Token;

    private Task<IReadOnlyList<TelegramCall>> MessagesAsync(long telegramId) =>
        Outbox.MessagesAsync(fixture.Factory, PlatformBotId(fixture.Services), telegramId);

    private static JsonNode Button(TelegramCall message) => message.Json("reply_markup")!["inline_keyboard"]![0]![0]!;

    private async Task<Cook?> FindCookAsync(long telegramId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        return await (
                from cook in db.Cooks.IgnoreQueryFilters()
                join owner in db.Users.IgnoreQueryFilters() on cook.OwnerUserId equals owner.Id
                where owner.TelegramUserId == telegramId
                select cook)
            .SingleOrDefaultAsync(Ct);
    }

    private async Task<RegistrationDraft?> DraftAsync(long telegramId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        return await (
                from draft in db.RegistrationDrafts
                join user in db.Users.IgnoreQueryFilters() on draft.UserId equals user.Id
                where user.TelegramUserId == telegramId
                select draft)
            .SingleOrDefaultAsync(Ct);
    }

    private async Task<int> EventCountAsync(long cookId, EventType type)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Events.IgnoreQueryFilters()
            .CountAsync(e => e.CookId == cookId && e.Type == type, Ct);
    }

    private async Task<string> SeedInviteAsync(InviteType type, TimeSpan lifetime)
    {
        // A support admin as the creator: every owner gets every new-cook alert, so tests add owners only when they
        // check owner alerts.
        var creator = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Support);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var token = Guid.NewGuid().ToString("N")[..22];
        db.Invites.Add(new Invite { Type = type, Token = token, CreatedBy = creator.UserId, ExpiresAt = DateTimeOffset.UtcNow + lifetime });
        await db.SaveChangesAsync(Ct);
        return token;
    }
}
