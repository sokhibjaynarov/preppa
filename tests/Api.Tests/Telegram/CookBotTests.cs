using System.Diagnostics;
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
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Tests.Shared;
using static Oshpazim.Api.Tests.Telegram.TelegramUpdates;

namespace Oshpazim.Api.Tests.Telegram;

/// <summary>SPEC "Buyruqlar" (cook bot), "Guruhga ulash"; "Qabul mezonlari": group in the panel within a minute, owner alerted on removal.</summary>
public sealed class CookBotTests(ApiPostgresFixture fixture)
{
    private static long _nextChatId = -1_000_000_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakeTelegramApi Api => fixture.Factory.Telegram;

    [Theory]
    [InlineData("/start", "")]
    [InlineData("/menu", "")]
    [InlineData("/start m_42", "&m=42")]
    [InlineData("/orders", "&p=orders")]
    public async Task Commands_ReplyWithAMiniAppButton(string command, string query)
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var user = User(ApiSeed.NextTelegramId());

        var reply = await SendAsync(cook, user, command);

        var button = reply.Json("reply_markup")!["inline_keyboard"]![0]![0]!;
        Assert.Equal($"{ApiFactory.MiniAppUrl}?b={cook.BotId}{query}", button["web_app"]!["url"]!.GetValue<string>());
        if (command != "/orders")
        {
            Assert.Contains($"Cook {cook.BotId}", reply.Field("text"), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Help_RepliesWithoutAButton()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);

        var reply = await SendAsync(cook, User(ApiSeed.NextTelegramId(), languageCode: "ru"), "/help");

        Assert.StartsWith("Меню и заказы", reply.Field("text"), StringComparison.Ordinal);
        Assert.Null(reply.Field("reply_markup"));
    }

    [Fact]
    public async Task CookAddsTheBotToAGroup_WithinAMinuteItIsInThePanel()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var chatId = NextChatId();

        var watch = Stopwatch.StartNew();
        await DeliverAsync(cook, MyChatMember(cook.BotId, chatId, cook.OwnerTelegramId, "left", "member", "IT Park ofis"));
        var groups = await GroupsAsync(cook);
        Assert.True(watch.Elapsed < TimeSpan.FromMinutes(1));

        var group = Assert.Single(groups)!;
        Assert.Equal(chatId, group["chatId"]!.GetValue<long>());
        Assert.Equal("IT Park ofis", group["title"]!.GetValue<string>());
        Assert.Equal("member", group["botStatus"]!.GetValue<string>());
        Assert.True(group["linked"]!.GetValue<bool>());
        Assert.Equal(12, group["memberCount"]!.GetValue<int>());
        Assert.Equal(1, await EventCountAsync(cook.CookId, EventType.GroupLinked));
        Assert.Contains(PlatformMessagesTo(cook.OwnerTelegramId), message => message.Field("text") == "Botingiz \"IT Park ofis\" guruhiga ulandi.");
    }

    [Fact]
    public async Task AdminAddsTheBot_TheGroupIsLinked()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var support = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Support);

        await DeliverAsync(cook, MyChatMember(cook.BotId, NextChatId(), support.TelegramId, "left", "administrator"));

        Assert.Equal("administrator", Assert.Single(await GroupsAsync(cook))!["botStatus"]!.GetValue<string>());
    }

    [Fact]
    public async Task SomeoneElseAddsTheBot_ItLeavesAndNothingIsLinked()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var chatId = NextChatId();

        await DeliverAsync(cook, MyChatMember(cook.BotId, chatId, ApiSeed.NextTelegramId(), "left", "member"));

        Assert.Empty(await GroupsAsync(cook));
        Assert.Contains(Api.CallsTo(cook.BotId, "leaveChat"), call => call.Field("chat_id") == chatId.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task BotRemovedFromTheGroup_IsRecordedAndTheCookAndOwnersAreAlerted()
    {
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var chatId = NextChatId();
        await DeliverAsync(cook, MyChatMember(cook.BotId, chatId, cook.OwnerTelegramId, "left", "member", "Bank ofis"));

        var watch = Stopwatch.StartNew();
        await DeliverAsync(cook, MyChatMember(cook.BotId, chatId, ApiSeed.NextTelegramId(), "member", "kicked", "Bank ofis"));

        var group = Assert.Single(await GroupsAsync(cook))!;
        Assert.False(group["linked"]!.GetValue<bool>());
        Assert.Equal("kicked", group["botStatus"]!.GetValue<string>());
        Assert.NotNull(group["botRemovedAt"]);
        Assert.Equal(1, await EventCountAsync(cook.CookId, EventType.GroupUnlinked));
        Assert.Contains(PlatformMessagesTo(owner.TelegramId), message => message.Field("text") == $"Cook {cook.BotId}: bot \"Bank ofis\" guruhidan chiqarildi.");
        Assert.Contains(PlatformMessagesTo(cook.OwnerTelegramId), message => message.Field("text")!.StartsWith("Botingiz \"Bank ofis\" guruhidan chiqarildi.", StringComparison.Ordinal));
        Assert.True(watch.Elapsed < TimeSpan.FromMinutes(1));

        // Added back by the cook: linked again, the same row.
        await DeliverAsync(cook, MyChatMember(cook.BotId, chatId, cook.OwnerTelegramId, "kicked", "member", "Bank ofis"));
        var again = Assert.Single(await GroupsAsync(cook))!;
        Assert.True(again["linked"]!.GetValue<bool>());
        Assert.Equal(group["id"]!.GetValue<long>(), again["id"]!.GetValue<long>());
    }

    [Fact]
    public async Task PromotionInALinkedGroup_ByAGroupAdmin_KeepsItLinked()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var chatId = NextChatId();
        await DeliverAsync(cook, MyChatMember(cook.BotId, chatId, cook.OwnerTelegramId, "left", "member"));

        await DeliverAsync(cook, MyChatMember(cook.BotId, chatId, ApiSeed.NextTelegramId(), "member", "administrator"));

        var group = Assert.Single(await GroupsAsync(cook))!;
        Assert.Equal("administrator", group["botStatus"]!.GetValue<string>());
        Assert.True(group["linked"]!.GetValue<bool>());
        Assert.DoesNotContain(Api.CallsTo(cook.BotId, "leaveChat"), call => call.Field("chat_id") == chatId.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task GroupBecomesASupergroup_TheChatIdFollows()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var oldChatId = NextChatId();
        var newChatId = NextChatId();
        await DeliverAsync(cook, MyChatMember(cook.BotId, oldChatId, cook.OwnerTelegramId, "left", "member", chatType: "group"));

        await DeliverAsync(cook, Migrate(oldChatId, newChatId));

        Assert.Equal(newChatId, Assert.Single(await GroupsAsync(cook))!["chatId"]!.GetValue<long>());
    }

    [Fact]
    public async Task AnotherCooksGroups_AreNotListed()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var other = await ApiSeed.SeedCookAsync(fixture.Services);
        await DeliverAsync(other, MyChatMember(other.BotId, NextChatId(), other.OwnerTelegramId, "left", "member"));

        Assert.Empty(await GroupsAsync(cook));
        Assert.Single(await GroupsAsync(other));
    }

    private static long NextChatId() => Interlocked.Decrement(ref _nextChatId);

    private async Task<TelegramCall> SendAsync(SeededCook cook, JsonObject user, string text)
    {
        await DeliverAsync(cook, Text(user, text));
        return Api.CallsTo(cook.BotId, "sendMessage").Single(call => call.Field("chat_id") == user["id"]!.ToString());
    }

    private async Task DeliverAsync(SeededCook cook, JsonObject update)
    {
        using var client = fixture.CreateClient();
        using var response = await PostAsync(client, cook.BotId, cook.WebhookSecret, update, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<JsonArray> GroupsAsync(SeededCook cook)
    {
        var token = fixture.Services.GetRequiredService<JwtIssuer>()
            .IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, [Roles.Customer, Roles.Cook]).Token;
        using var client = fixture.CreateClient(token);
        return (await client.GetFromJsonAsync<JsonArray>("/api/cook/groups", Ct))!;
    }

    private IReadOnlyList<TelegramCall> PlatformMessagesTo(long telegramId) =>
        [.. Api.CallsTo(PlatformBotId(fixture.Services), "sendMessage").Where(call => call.Field("chat_id") == telegramId.ToString(CultureInfo.InvariantCulture))];

    private async Task<int> EventCountAsync(long cookId, EventType type)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Events.IgnoreQueryFilters()
            .CountAsync(e => e.CookId == cookId && e.Type == type, Ct);
    }
}
