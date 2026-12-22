using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Auth;
using Preppa.Api.Telegram;
using Preppa.Api.Tests.Seed;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain.Cooks;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Tests.Shared;
using static Preppa.Api.Tests.Telegram.TelegramUpdates;

namespace Preppa.Api.Tests.Owner;

/// <summary>
/// "Botni uzish" (audit 2026-12-22): a cook whose bot is gone for good (deleted in BotFather) gets another one. The dead
/// bot is taken off the cook; the cook's next bot takes its place, and the groups come back with their addresses once it
/// is added to them. On a database of its own with no worker (<see cref="IsolatedApi"/>).
/// </summary>
public sealed class CookBotUnlinkTests(IsolatedApi api) : IClassFixture<IsolatedApi>
{
    private const string Reason = "Bot BotFather'da o'chirilgan";

    private static long _nextBotId = 97_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private long PlatformId => PlatformBotId(api.Services);

    [Fact]
    public async Task DeadBot_IsTakenOffTheCook_WhoGetsANewCreateButton()
    {
        var cook = await CookWithBotAsync("eski_bot", CookBotStatus.TokenRevoked);
        var chatId = await LinkedGroupAsync(cook);
        var customerId = await CustomerAsync(cook.CookId);
        await api.WithDbAsync(db => db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO webhook_checks (bot_id, cook_id, checked_at, pending_update_count, url_matches, check_error)
            VALUES ({cook.BotId}, {cook.CookId}, now(), 0, false, '401 Unauthorized')
            """, Ct));
        using var owner = await AdminAsync(AdminRole.Owner);

        using var response = await UnlinkAsync(owner, cook.CookId, Reason);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var row = await BotAsync(cook.CookId);
        Assert.Equal((CookBotStatus.Disabled, false), (row.Status, row.CookChatAccess));
        var group = await GroupAsync(chatId);
        Assert.Equal(GroupBotStatus.Left, group.BotStatus);
        Assert.NotNull(group.BotRemovedAt);
        Assert.False(await api.WithDbAsync(db => db.CookCustomers.IgnoreQueryFilters().Where(customer => customer.Id == customerId).Select(customer => customer.CanMessage).SingleAsync(Ct)));
        Assert.False(await api.WithDbAsync(db => db.WebhookChecks.AnyAsync(check => check.BotId == cook.BotId, Ct)));

        var audit = await api.WithDbAsync(db => db.AuditLog.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(entry => entry.CookId == cook.CookId && entry.Action == "bot.unlink", Ct));
        Assert.Equal(Reason, audit.Reason);
        Assert.Contains("eski_bot", audit.Before, StringComparison.Ordinal);
        Assert.DoesNotContain(cook.Token, audit.Before + audit.After, StringComparison.Ordinal);

        var message = Assert.Single(await MessagesAsync(cook.OwnerTelegramId, since: cook.LastMessageId));
        Assert.Contains("@eski_bot", message["text"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.StartsWith("https://t.me/newbot/", Button(message), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CooksNextBot_TakesThePlaceOfTheOldOne_AndTheGroupComesBackWithItsAddresses()
    {
        var cook = await CookWithBotAsync("oldingi_bot", CookBotStatus.TokenRevoked);
        var chatId = await LinkedGroupAsync(cook);
        var before = await GroupAsync(chatId);
        await AddressAsync(cook.CookId, before.Id);
        using var owner = await AdminAsync(AdminRole.Owner);
        (await UnlinkAsync(owner, cook.CookId, Reason)).Dispose();

        var newBotId = NextBotId();
        var token = Token(newBotId);
        api.Telegram.SetManagedBotToken(newBotId, token);
        using var client = api.Factory.CreateClient();
        await DeliverAsync(client, ManagedBot(cook.OwnerTelegramId, newBotId, "yangi_bot"));

        var row = await BotAsync(cook.CookId);
        Assert.Equal((newBotId, "yangi_bot", CookBotStatus.Active), (row.BotId, row.Username, row.Status));
        Assert.Equal(token, ManagedBotTests.Unprotect(api.Services, row));
        Assert.Null(row.ProfileSyncedAt);
        Assert.Null(row.HasMainWebApp);
        Assert.NotEqual(cook.WebhookSecret, row.WebhookSecret);
        Assert.Equal(8, await api.WithDbAsync(db => db.CookBotSetupSteps.IgnoreQueryFilters().CountAsync(step => step.CookBotId == row.Id && step.DoneAt == null, Ct)));

        // The cook adds the new bot to the same group with the same link.
        (await PostAsync(client, newBotId, row.WebhookSecret, GroupText(chatId, 1, $"/start@yangi_bot g_{await GroupTokenAsync(cook.CookId)}"), Ct)).EnsureSuccessStatusCode();
        var after = await GroupAsync(chatId);
        Assert.Equal((before.Id, GroupBotStatus.Member), (after.Id, after.BotStatus));
        Assert.Null(after.BotRemovedAt);
        Assert.Equal(1, await api.WithDbAsync(db => db.GroupAddresses.IgnoreQueryFilters().CountAsync(link => link.GroupId == after.Id, Ct)));

        // The old bot's webhook is nobody's any more.
        using var late = await PostAsync(client, cook.BotId, cook.WebhookSecret, Text(User(1), "/start"), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, late.StatusCode);
    }

    [Fact]
    public async Task UntilThen_TheCookIsWithoutABot_Everywhere()
    {
        var cook = await CookWithBotAsync("yoq_bot", CookBotStatus.TokenRevoked);
        using var owner = await AdminAsync(AdminRole.Owner);
        (await UnlinkAsync(owner, cook.CookId, Reason)).Dispose();
        using var client = api.Factory.CreateClient();
        using var panel = api.Factory.CreateClient();
        panel.DefaultRequestHeaders.Authorization = Bearer(api.Services.GetRequiredService<JwtIssuer>()
            .IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, [Roles.Cook]).Token);

        Assert.Null((await GetAsync(panel, "/api/cook/settings"))!["bot"]);
        var start = (await GetAsync(panel, "/api/cook/start"))!;
        Assert.False(start["botReady"]!.GetValue<bool>());
        Assert.Null(start["botUsername"]);
        using (var link = await panel.GetAsync(new Uri("/api/cook/group-link", UriKind.Relative), Ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, link.StatusCode);
        }

        // The admin's card still tells what happened to the old one.
        Assert.Equal("disabled", (await GetAsync(owner, $"/api/admin/cooks/{cook.CookId}/bot"))!["bot"]!["status"]!.GetValue<string>());

        // "/start" in the platform bot: "create your bot", as for a cook who never had one.
        var last = await LastMessageIdAsync();
        await DeliverAsync(client, Text(User(cook.OwnerTelegramId), "/start"));
        var status = (await MessagesAsync(cook.OwnerTelegramId, last))[^1];
        Assert.StartsWith("https://t.me/newbot/", Button(status), StringComparison.Ordinal);

        // A notice for the cook: from the platform bot, without the "your bot does not work" hint.
        last = await LastMessageIdAsync();
        await api.WithDbAsync(async db =>
        {
            await using var scope = api.Services.CreateAsyncScope();
            var messenger = scope.ServiceProvider.GetRequiredService<CookMessenger>();
            await messenger.SendAsync((await messenger.ChatAsync(cook.CookId, Ct))!, "Sinov xabari", Ct);
            return await scope.ServiceProvider.GetRequiredService<Infrastructure.Persistence.PreppaDbContext>().SaveChangesAsync(Ct);
        });
        var notice = Assert.Single(await MessagesAsync(cook.OwnerTelegramId, last));
        Assert.Equal("Sinov xabari", notice["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task OldBotsNewToken_DoesNotBringItBack()
    {
        var cook = await CookWithBotAsync("qaytmas_bot", CookBotStatus.TokenRevoked);
        using var owner = await AdminAsync(AdminRole.Owner);
        (await UnlinkAsync(owner, cook.CookId, Reason)).Dispose();
        using var client = api.Factory.CreateClient();
        api.Telegram.SetManagedBotToken(cook.BotId, Token(cook.BotId));

        await DeliverAsync(client, ManagedBot(cook.OwnerTelegramId, cook.BotId, "qaytmas_bot"));
        using var refresh = await owner.PostAsync(new Uri($"/api/admin/cooks/{cook.CookId}/bot/refresh-token", UriKind.Relative), null, Ct);

        Assert.Equal(HttpStatusCode.NotFound, refresh.StatusCode);
        Assert.Equal(CookBotStatus.Disabled, (await BotAsync(cook.CookId)).Status);
    }

    [Fact]
    public async Task WorkingBot_IsNotTakenOff()
    {
        var cook = await CookWithBotAsync("ishlaydi_bot", CookBotStatus.Active);
        var chatId = await LinkedGroupAsync(cook);
        using var owner = await AdminAsync(AdminRole.Owner);

        using var response = await UnlinkAsync(owner, cook.CookId, Reason);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("bot_active", (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["title"]!.GetValue<string>());
        Assert.Equal(CookBotStatus.Active, (await BotAsync(cook.CookId)).Status);
        Assert.Null((await GroupAsync(chatId)).BotRemovedAt);
    }

    [Fact]
    public async Task Unlink_NeedsAReason_ABot_AndAnOwner()
    {
        var cook = await CookWithBotAsync("qoida_bot", CookBotStatus.TokenRevoked);
        var botless = await PlatformBotTests.RegisterCookAsync(api.Factory, User(ApiSeed.NextTelegramId()));
        using var owner = await AdminAsync(AdminRole.Owner);
        using var support = await AdminAsync(AdminRole.Support);

        using (var noReason = await UnlinkAsync(owner, cook.CookId, " a "))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        }

        using (var refused = await UnlinkAsync(support, cook.CookId, Reason))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using (var none = await UnlinkAsync(owner, botless.CookId, Reason))
        {
            Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        }

        Assert.Equal(CookBotStatus.TokenRevoked, (await BotAsync(cook.CookId)).Status);
        (await UnlinkAsync(owner, cook.CookId, Reason)).Dispose();
        using var twice = await UnlinkAsync(owner, cook.CookId, Reason);
        Assert.Equal(HttpStatusCode.NotFound, twice.StatusCode);
    }

    [Fact]
    public async Task CookWithoutAnOwner_IsUnlinkedQuietly_AndTheNextOwnerCreatesABot()
    {
        var cook = await CookWithBotAsync("egasiz_bot", CookBotStatus.TokenRevoked);
        await api.WithDbAsync(db => db.Cooks.IgnoreQueryFilters().Where(row => row.Id == cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.OwnerUserId, (long?)null), Ct));
        using var owner = await AdminAsync(AdminRole.Owner);

        using var response = await UnlinkAsync(owner, cook.CookId, Reason);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await MessagesAsync(cook.OwnerTelegramId, cook.LastMessageId));
    }

    // ---- helpers ----

    private sealed record Cook(
        long CookId, long OwnerUserId, long OwnerTelegramId, long BotId, string Token, string WebhookSecret, long LastMessageId);

    private static long NextBotId() => Interlocked.Increment(ref _nextBotId);

    private static string Token(long botId) => $"{botId.ToString(CultureInfo.InvariantCulture)}:{Guid.NewGuid():N}";

    /// <summary>A registered cook whose bot was linked by a real <c>managed_bot</c> update and has this status now.</summary>
    private async Task<Cook> CookWithBotAsync(string username, CookBotStatus status)
    {
        var cook = await PlatformBotTests.RegisterCookAsync(api.Factory, User(ApiSeed.NextTelegramId()));
        var botId = NextBotId();
        var token = Token(botId);
        api.Telegram.SetManagedBotToken(botId, token);
        using var client = api.Factory.CreateClient();
        await DeliverAsync(client, ManagedBot(cook.OwnerTelegramId, botId, username));
        await api.WithDbAsync(db => db.CookBots.IgnoreQueryFilters().Where(bot => bot.BotId == botId)
            .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.Status, status).SetProperty(bot => bot.CookChatAccess, true)
                .SetProperty(bot => bot.HasMainWebApp, true), Ct));
        var row = await BotAsync(cook.CookId);
        return new Cook(cook.CookId, cook.OwnerUserId, cook.OwnerTelegramId, botId, token, row.WebhookSecret, await LastMessageIdAsync());
    }

    private async Task<long> LinkedGroupAsync(Cook cook)
    {
        var chatId = -1_009_700_000_000 - ApiSeed.NextTelegramId();
        await api.WithDbAsync(async db =>
        {
            db.TgGroups.Add(new TgGroup
            {
                CookId = cook.CookId, CookBotId = (await BotAsync(cook.CookId)).Id, ChatId = chatId, Title = "IT Park", BotStatus = GroupBotStatus.Member,
            });
            return await db.SaveChangesAsync(Ct);
        });
        return chatId;
    }

    private Task AddressAsync(long cookId, long groupId) => api.WithDbAsync(async db =>
    {
        var address = new Address { CookId = cookId, Name = "A blok", Kind = AddressKind.Shared, Lat = 41.3, Lng = 69.2 };
        db.Addresses.Add(address);
        await db.SaveChangesAsync(Ct);
        db.GroupAddresses.Add(new GroupAddress { CookId = cookId, GroupId = groupId, AddressId = address.Id });
        return await db.SaveChangesAsync(Ct);
    });

    private Task<long> CustomerAsync(long cookId) => api.WithDbAsync(async db =>
    {
        var user = new User { TelegramUserId = ApiSeed.NextTelegramId(), FirstName = "Mijoz" };
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        var profile = new CookCustomer { CookId = cookId, UserId = user.Id, CanMessage = true };
        db.CookCustomers.Add(profile);
        await db.SaveChangesAsync(Ct);
        return profile.Id;
    });

    private async Task<string> GroupTokenAsync(long cookId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GroupLinks>().ActiveTokenAsync(cookId, Ct);
    }

    private async Task<HttpClient> AdminAsync(AdminRole role)
    {
        var client = api.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = Bearer(await StatsSeed.AdminTokenAsync(api.Services, role));
        return client;
    }

    private static Task<HttpResponseMessage> UnlinkAsync(HttpClient client, long cookId, string reason) =>
        client.PostAsJsonAsync($"/api/admin/cooks/{cookId}/bot/unlink", new { reason }, Ct);

    private static async Task<JsonObject?> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonObject>(Ct);
    }

    private async Task DeliverAsync(HttpClient client, JsonObject update)
    {
        using var response = await PostAsync(client, PlatformId, PlatformSecret(api.Services), update, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private Task<CookBot> BotAsync(long cookId) => api.WithDbAsync(db =>
        db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(bot => bot.CookId == cookId, Ct));

    private Task<TgGroup> GroupAsync(long chatId) => api.WithDbAsync(db =>
        db.TgGroups.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(group => group.ChatId == chatId, Ct));

    private Task<long> LastMessageIdAsync() => api.WithDbAsync(async db => await db.OutboxMessages.MaxAsync(message => (long?)message.Id, Ct) ?? 0);

    /// <summary>What was queued for the chat after <paramref name="since"/> (nothing is sent: no worker runs).</summary>
    private async Task<List<JsonNode>> MessagesAsync(long chatId, long since)
    {
        var payloads = await api.WithDbAsync(db => db.OutboxMessages.AsNoTracking()
            .Where(message => message.ChatId == chatId && message.Id > since && message.Method == "sendMessage")
            .OrderBy(message => message.Id).Select(message => message.Payload!).ToListAsync(Ct));
        return [.. payloads.Select(payload => JsonNode.Parse(payload)!)];
    }

    /// <summary>The address of the message's first button.</summary>
    private static string Button(JsonNode message)
    {
        using var document = JsonDocument.Parse(message.ToJsonString());
        return Urls(document.RootElement).First();
    }

    private static IEnumerable<string> Urls(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(property =>
            property.Name == "url" && property.Value.ValueKind == JsonValueKind.String ? [property.Value.GetString()!] : Urls(property.Value)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Urls),
        _ => [],
    };
}
