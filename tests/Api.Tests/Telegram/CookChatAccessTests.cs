using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Tests.Shared;
using static Oshpazim.Api.Tests.Telegram.TelegramUpdates;

namespace Oshpazim.Api.Tests.Telegram;

/// <summary>
/// SPEC "Oshpazga xabarlar qaysi botdan": the cook's own bot knows the cook (<c>from.id</c> = the cook owner's
/// Telegram id, private chat) and records that it may write to them (<c>cook_bots.cook_chat_access</c>) when they
/// write to it or unblock it; a block turns it off. <c>/today</c> and <c>/summary</c> answer the cook only; anyone
/// else gets nothing, and the cook's chat alone gets them in its command menu.
/// </summary>
public sealed class CookChatAccessTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakeTelegramApi Api => fixture.Factory.Telegram;

    [Theory]
    [InlineData("/start")]
    [InlineData("/start cook")]
    public async Task CooksStart_TurnsAccessOn_AndGreetsTheCookWithThePanelButton(string start)
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services, cookChatAccess: false);

        await DeliverAsync(cook, Text(User(cook.OwnerTelegramId), start));

        Assert.True(await AccessAsync(cook));
        var reply = Assert.Single(await Outbox.MessagesAsync(fixture.Factory, cook.BotId, cook.OwnerTelegramId));
        Assert.Contains("Bu sizning botingiz", reply.Field("text"), StringComparison.Ordinal);
        Assert.Contains("/today", reply.Field("text"), StringComparison.Ordinal);
        var button = reply.Json("reply_markup")!["inline_keyboard"]![0]![0]!;
        Assert.Equal("Oshpaz paneli", button["text"]!.GetValue<string>());
        Assert.Equal($"{ApiFactory.MiniAppUrl}?b={cook.BotId}", button["web_app"]!["url"]!.GetValue<string>());
    }

    [Fact]
    public async Task CooksMenuLink_StillOpensTheMenu_AndTurnsAccessOn()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services, cookChatAccess: false);

        await DeliverAsync(cook, Text(User(cook.OwnerTelegramId), "/start m_42"));

        Assert.True(await AccessAsync(cook));
        var reply = Assert.Single(await Outbox.MessagesAsync(fixture.Factory, cook.BotId, cook.OwnerTelegramId));
        Assert.Equal($"{ApiFactory.MiniAppUrl}?b={cook.BotId}&m=42", reply.Json("reply_markup")!["inline_keyboard"]![0]![0]!["web_app"]!["url"]!.GetValue<string>());
    }

    public static TheoryData<string> CookUpdates => ["text", "write_access", "callback", "unblock"];

    [Theory]
    [MemberData(nameof(CookUpdates))]
    public async Task AnyPrivateSignOfTheCook_TurnsAccessOn(string kind)
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services, cookChatAccess: false);
        var owner = User(cook.OwnerTelegramId);

        await DeliverAsync(cook, kind switch
        {
            "text" => Text(owner, "salom"),
            "write_access" => WriteAccessAllowed(owner),
            "callback" => Callback(owner, "noop"),
            _ => PrivateMyChatMember(cook, "kicked", "member"),
        });

        Assert.True(await AccessAsync(cook));
    }

    [Fact]
    public async Task BlockingTheBot_TurnsAccessOff()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services, cookChatAccess: true);

        await DeliverAsync(cook, PrivateMyChatMember(cook, "member", "kicked"));

        Assert.False(await AccessAsync(cook));
    }

    [Fact]
    public async Task SomeoneElse_OrTheCookInAGroup_GivesNoAccess()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services, cookChatAccess: false);
        var other = await ApiSeed.SeedCookAsync(fixture.Services, cookChatAccess: false);
        var stranger = User(ApiSeed.NextTelegramId());

        await DeliverAsync(cook, Text(stranger, "/start cook"));
        await DeliverAsync(cook, Text(User(other.OwnerTelegramId), "/start"));
        await DeliverAsync(cook, GroupText(-1_000_777_000_001, cook.OwnerTelegramId, "salom"));

        Assert.False(await AccessAsync(cook));
        Assert.False(await AccessAsync(other));
        var reply = Assert.Single(await Outbox.MessagesAsync(fixture.Factory, cook.BotId, stranger["id"]!.GetValue<long>()));
        Assert.Contains("xush kelibsiz", reply.Field("text"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FirstAccess_PutsTodayAndSummaryInTheCooksMenu_Once()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services, cookChatAccess: false);

        await DeliverAsync(cook, Text(User(cook.OwnerTelegramId), "/start"));
        await DeliverAsync(cook, Text(User(cook.OwnerTelegramId), "/start"));
        await Outbox.DrainedAsync(fixture.Services, cook.OwnerTelegramId);

        var call = Assert.Single(Api.CallsTo(cook.BotId, "setMyCommands"));
        Assert.Equal("chat", call.Json("scope")!["type"]!.GetValue<string>());
        Assert.Equal(cook.OwnerTelegramId, call.Json("scope")!["chat_id"]!.GetValue<long>());
        var commands = call.Json("commands")!.AsArray().Select(command => command!["command"]!.GetValue<string>()).ToList();
        Assert.Equal(["start", "menu", "orders", "today", "summary", "language", "help"], commands);
    }

    [Fact]
    public async Task TodayAndSummary_InTheCooksBot_AnswerTheCook()
    {
        var world = await CustomerApi.SeedWorldAsync(fixture.Services);
        await Deadlines.DeadlineWorld.OrderAsync(fixture, world, "Dilnoza");

        await DeliverAsync(world.Cook, Text(User(world.Cook.OwnerTelegramId), "/today"));
        var today = Assert.Single(await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, world.Cook.OwnerTelegramId));
        await DeliverAsync(world.Cook, Text(User(world.Cook.OwnerTelegramId), "/summary"));
        var all = await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, world.Cook.OwnerTelegramId);

        Assert.Contains("Buyurtmalar: 1 ta, jami 35 000 so'm.", today.Field("text"), StringComparison.Ordinal);
        Assert.Contains(all.Skip(1), call => call.Field("text")!.Contains("joriy holat", StringComparison.Ordinal));
        Assert.Empty(await Outbox.MessagesAsync(fixture.Factory, TelegramUpdates.PlatformBotId(fixture.Services), world.Cook.OwnerTelegramId));
    }

    [Fact]
    public async Task TodayAndSummary_FromACustomer_GetNothing()
    {
        var world = await CustomerApi.SeedWorldAsync(fixture.Services);
        var (customer, _) = await Deadlines.DeadlineWorld.OrderAsync(fixture, world, "Dilnoza");
        var before = (await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId)).Count;
        var access = await AccessAsync(world.Cook);

        await DeliverAsync(world.Cook, Text(User(customer.TelegramId), "/today"));
        await DeliverAsync(world.Cook, Text(User(customer.TelegramId), "/summary"));

        Assert.Equal(before, (await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId)).Count);
        Assert.Equal(access, await AccessAsync(world.Cook));
    }

    private static JsonObject PrivateMyChatMember(SeededCook cook, string oldStatus, string newStatus)
    {
        var update = MyChatMember(cook.BotId, cook.OwnerTelegramId, cook.OwnerTelegramId, oldStatus, newStatus, chatType: "private");
        update["my_chat_member"]!["chat"] = new JsonObject { ["id"] = cook.OwnerTelegramId, ["type"] = "private", ["first_name"] = "Owner" };
        return update;
    }

    private async Task DeliverAsync(SeededCook cook, JsonObject update)
    {
        using var client = fixture.CreateClient();
        using var response = await PostAsync(client, cook.BotId, cook.WebhookSecret, update, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<bool> AccessAsync(SeededCook cook)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().CookBots.IgnoreQueryFilters()
            .Where(bot => bot.BotId == cook.BotId).Select(bot => bot.CookChatAccess).SingleAsync(Ct);
    }
}
