using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Admin;
using Preppa.Api.Auth;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Analytics;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Tests.Shared;
using static Preppa.Api.Tests.Telegram.TelegramUpdates;

namespace Preppa.Api.Tests.Telegram;

/// <summary>
/// SPEC "Buyruqlar" (cook bot), "Guruhga ulash" (<c>startgroup=g_&lt;token&gt;</c>); "Qabul mezonlari": group in the
/// panel within a minute, cook and owner alerted when the bot is removed.
/// </summary>
public sealed class CookBotTests(ApiPostgresFixture fixture)
{
    private static long _nextChatId = -1_000_000_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakeTelegramApi Api => fixture.Factory.Telegram;

    /// <summary>The cook's current (not revoked) group link token.</summary>
    internal static async Task<string> ActiveGroupTokenAsync(IServiceProvider services, long cookId)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().GroupLinkTokens.IgnoreQueryFilters()
            .Where(token => token.CookId == cookId && token.RevokedAt == null)
            .Select(token => token.Token)
            .SingleAsync(TestContext.Current.CancellationToken);
    }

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
    public async Task GroupLinkEndpoint_GivesTheStartGroupLinkWithTheCooksToken()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);

        var link = await GroupLinkAsync(cook);

        var token = await ActiveGroupTokenAsync(fixture.Services, cook.CookId);
        Assert.Matches("^[A-Za-z0-9_-]{22}$", token);
        Assert.Equal($"https://t.me/cook_{cook.BotId}_bot?startgroup=g_{token}", link);
        Assert.Equal(link, await GroupLinkAsync(cook));
    }

    [Fact]
    public async Task AnyoneAddsTheBotThroughTheCooksLink_WithinAMinuteTheGroupIsInThePanel()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var chatId = NextChatId();

        var watch = Stopwatch.StartNew();
        await LinkGroupAsync(cook, chatId, "IT Park ofis", addedBy: ApiSeed.NextTelegramId());
        var groups = await GroupsAsync(cook);
        Assert.True(watch.Elapsed < TimeSpan.FromMinutes(1));

        var group = Assert.Single(groups)!;
        Assert.Equal(chatId, group["chatId"]!.GetValue<long>());
        Assert.Equal("IT Park ofis", group["title"]!.GetValue<string>());
        Assert.Equal("member", group["botStatus"]!.GetValue<string>());
        Assert.True(group["linked"]!.GetValue<bool>());
        Assert.Equal(12, group["memberCount"]!.GetValue<int>());
        Assert.Equal(1, await EventCountAsync(cook.CookId, EventType.GroupLinked));
        Assert.Contains(await CookMessagesAsync(cook), message => message.Field("text") == "Botingiz \"IT Park ofis\" guruhiga ulandi.");
    }

    [Fact]
    public async Task LinkedGroup_PostsInTheCooksLanguageUntilChanged()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
            await db.Users.IgnoreQueryFilters().Where(user => user.Id == cook.OwnerUserId)
                .ExecuteUpdateAsync(set => set.SetProperty(user => user.Language, Language.Ru), TestContext.Current.CancellationToken);
        }

        await LinkGroupAsync(cook, NextChatId(), "Ofis", addedBy: ApiSeed.NextTelegramId());

        var group = Assert.Single(await GroupsAsync(cook))!;
        Assert.Equal("ru", group["language"]!.GetValue<string>());
        Assert.Empty(group["addressIds"]!.AsArray());
    }

    [Fact]
    public async Task OneToken_LinksSeveralGroups()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);

        await LinkGroupAsync(cook, NextChatId(), "Bank ofis");
        await LinkGroupAsync(cook, NextChatId(), "IT ofis");

        Assert.Equal(2, (await GroupsAsync(cook)).Count(group => group!["linked"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task RevokedToken_DoesNotLink_AndTheBotLeaves()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        await GroupLinkAsync(cook);
        var old = await ActiveGroupTokenAsync(fixture.Services, cook.CookId);

        var rotated = await RotateGroupLinkAsync(cook);
        var chatId = NextChatId();
        await DeliverAsync(cook, MyChatMember(cook.BotId, chatId, ApiSeed.NextTelegramId(), "left", "member"));
        await DeliverAsync(cook, GroupText(chatId, ApiSeed.NextTelegramId(), $"/start@cook_{cook.BotId}_bot g_{old}"));

        Assert.DoesNotContain(old, rotated, StringComparison.Ordinal);
        Assert.Empty(await GroupsAsync(cook));
        await Outbox.DrainedAsync(fixture.Services, chatId);
        Assert.Contains(Api.CallsTo(cook.BotId, "leaveChat"), call => call.Field("chat_id") == Text(chatId));

        // The new link works.
        await LinkGroupAsync(cook, NextChatId(), "Yangi ofis");
        Assert.Single(await GroupsAsync(cook));
    }

    [Fact]
    public async Task AnotherCooksToken_DoesNotLink()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var other = await ApiSeed.SeedCookAsync(fixture.Services);
        await GroupLinkAsync(other);
        var chatId = NextChatId();

        await DeliverAsync(cook, GroupText(chatId, ApiSeed.NextTelegramId(), $"/start@cook_{cook.BotId}_bot g_{await ActiveGroupTokenAsync(fixture.Services, other.CookId)}"));

        Assert.Empty(await GroupsAsync(cook));
        Assert.Empty(await GroupsAsync(other));
    }

    // Audit 2026-12-22: anyone in a group can write this, or press an old link. A bot that belongs there stays.
    [Fact]
    public async Task WrongOrOldToken_InALinkedGroup_ChangesNothing_AndTheBotStays()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var chatId = NextChatId();
        await LinkGroupAsync(cook, chatId, "IT Park");
        var old = await ActiveGroupTokenAsync(fixture.Services, cook.CookId);
        await RotateGroupLinkAsync(cook);

        foreach (var payload in new[] { "g_x", $"g_{old}" })
        {
            await DeliverAsync(cook, GroupText(chatId, ApiSeed.NextTelegramId(), $"/start@cook_{cook.BotId}_bot {payload}", "IT Park"));
        }

        await Outbox.DrainedAsync(fixture.Services, chatId);
        Assert.True(Assert.Single(await GroupsAsync(cook))!["linked"]!.GetValue<bool>());
        Assert.DoesNotContain(Api.CallsTo(cook.BotId, "leaveChat"), call => call.Field("chat_id") == Text(chatId));
    }

    [Fact]
    public async Task CommandForAnotherBot_IsNotThisBotsBusiness_ItStays()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var other = await ApiSeed.SeedCookAsync(fixture.Services);
        await GroupLinkAsync(other);
        var chatId = NextChatId();

        // An administrator bot sees every message of the group, the other cook's link too.
        await DeliverAsync(cook, GroupText(chatId, other.OwnerTelegramId, $"/start@Cook_{other.BotId}_bot g_{await ActiveGroupTokenAsync(fixture.Services, other.CookId)}"));

        await Outbox.DrainedAsync(fixture.Services, chatId);
        Assert.DoesNotContain(Api.CallsTo(cook.BotId, "leaveChat"), call => call.Field("chat_id") == Text(chatId));
        Assert.Empty(await GroupsAsync(cook));
    }

    [Fact]
    public async Task CooksOwnToken_LinksTheGroup_WhateverTheBotIsCalledNow()
    {
        // The name after the @ is only a hint: the stored username may be older than the bot's.
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        await GroupLinkAsync(cook);
        var token = await ActiveGroupTokenAsync(fixture.Services, cook.CookId);

        await DeliverAsync(cook, GroupText(NextChatId(), cook.OwnerTelegramId, $"/start@yangi_nom_bot g_{token}"));

        Assert.True(Assert.Single(await GroupsAsync(cook))!["linked"]!.GetValue<bool>());
    }

    [Fact]
    public async Task BotAddedWithoutTheLink_IsNotLinked()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);

        await DeliverAsync(cook, MyChatMember(cook.BotId, NextChatId(), cook.OwnerTelegramId, "left", "member"));

        Assert.Empty(await GroupsAsync(cook));
    }

    [Fact]
    public async Task BotRemovedFromTheGroup_IsRecordedAndTheCookAndOwnersAreAlerted()
    {
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var chatId = NextChatId();
        await LinkGroupAsync(cook, chatId, "Bank ofis");

        await DeliverAsync(cook, MyChatMember(cook.BotId, chatId, ApiSeed.NextTelegramId(), "member", "kicked", "Bank ofis"));

        var group = Assert.Single(await GroupsAsync(cook))!;
        Assert.False(group["linked"]!.GetValue<bool>());
        Assert.Equal("kicked", group["botStatus"]!.GetValue<string>());
        Assert.NotNull(group["botRemovedAt"]);
        Assert.Equal(1, await EventCountAsync(cook.CookId, EventType.GroupUnlinked));
        Assert.Contains(await PlatformMessagesAsync(owner.TelegramId), message => message.Field("text") == $"Cook {cook.BotId}: bot \"Bank ofis\" guruhidan chiqarildi.");
        Assert.Contains(await CookMessagesAsync(cook), message => message.Field("text")!.StartsWith("Botingiz \"Bank ofis\" guruhidan chiqarildi.", StringComparison.Ordinal));

        // Added back through the link: linked again, the same row.
        await LinkGroupAsync(cook, chatId, "Bank ofis");
        var again = Assert.Single(await GroupsAsync(cook))!;
        Assert.True(again["linked"]!.GetValue<bool>());
        Assert.Equal(group["id"]!.GetValue<long>(), again["id"]!.GetValue<long>());
    }

    // Acceptance "dashboard'da ko'rinadi (8-qadam)": a bot restricted out of a supergroup (restricted, is_member false)
    // is a removal like a kick, through the real handler, and the dashboard lists it.
    [Fact]
    public async Task BotRestrictedOutOfTheGroup_ShowsOnTheDashboard()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var chatId = NextChatId();
        await LinkGroupAsync(cook, chatId, "Restricted ofis");

        var update = MyChatMember(cook.BotId, chatId, ApiSeed.NextTelegramId(), "member", "member", "Restricted ofis");
        var member = update["my_chat_member"]!["new_chat_member"]!.AsObject();
        member["status"] = "restricted";
        member["is_member"] = false;
        member["until_date"] = 0;
        foreach (var right in new[]
        {
            "can_send_messages", "can_send_audios", "can_send_documents", "can_send_photos", "can_send_videos",
            "can_send_video_notes", "can_send_voice_notes", "can_send_polls", "can_send_other_messages",
            "can_add_web_page_previews", "can_change_info", "can_invite_users", "can_pin_messages", "can_manage_topics",
        })
        {
            member[right] = false;
        }

        await DeliverAsync(cook, update);

        Assert.NotNull(Assert.Single(await GroupsAsync(cook))!["botRemovedAt"]);
        DashboardResponse dashboard;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            dashboard = await AdminDashboardEndpoints.BuildAsync(
                scope.ServiceProvider.GetRequiredService<PlatformStats>(),
                scope.ServiceProvider.GetRequiredService<PreppaDbContext>(),
                [cook.CookId],
                TestContext.Current.CancellationToken);
        }

        Assert.Contains(dashboard.Attention, item => item is { Kind: AttentionKind.BotRemoved, Group: "Restricted ofis" } && item.CookId == cook.CookId);
    }

    [Fact]
    public async Task RemovalAlerts_AreRetriedUntilTelegramTakesThem()
    {
        // C5: alerts are written in the same transaction as the removal and sent from the outbox, which retries.
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var chatId = NextChatId();
        await LinkGroupAsync(cook, chatId, "Retry ofis");
        var platformId = PlatformBotId(fixture.Services);
        var ownerChat = Text(owner.TelegramId);
        Api.Enqueue(
            platformId,
            "sendMessage",
            // Only this cook's alert: another test's owner alert reaches this owner too and must not take the 502s.
            call => call.Field("chat_id") == ownerChat && call.Field("text")!.Contains($"Cook {cook.BotId}:", StringComparison.Ordinal),
            FakeTelegramResponse.Error(502, "Bad Gateway"),
            FakeTelegramResponse.Error(502, "Bad Gateway"));

        await DeliverAsync(cook, MyChatMember(cook.BotId, chatId, ApiSeed.NextTelegramId(), "member", "kicked", "Retry ofis"));

        var attempts = (await PlatformMessagesAsync(owner.TelegramId))
            .Where(call => call.Field("text") == $"Cook {cook.BotId}: bot \"Retry ofis\" guruhidan chiqarildi.")
            .ToList();
        Assert.Equal(3, attempts.Count);
        await using var scope = fixture.Services.CreateAsyncScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().OutboxMessages
            .AnyAsync(message => message.ChatId == owner.TelegramId && message.Attempts == 2 && message.SentAt != null, Ct));
    }

    [Fact]
    public async Task PromotionInALinkedGroup_KeepsItLinked()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var chatId = NextChatId();
        await LinkGroupAsync(cook, chatId, "IT ofis");

        await DeliverAsync(cook, MyChatMember(cook.BotId, chatId, ApiSeed.NextTelegramId(), "member", "administrator"));

        var group = Assert.Single(await GroupsAsync(cook))!;
        Assert.Equal("administrator", group["botStatus"]!.GetValue<string>());
        Assert.True(group["linked"]!.GetValue<bool>());
    }

    [Fact]
    public async Task GroupBecomesASupergroup_TheChatIdFollows()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var oldChatId = NextChatId();
        var newChatId = NextChatId();
        await LinkGroupAsync(cook, oldChatId, "IT ofis", chatType: "group");

        await DeliverAsync(cook, Migrate(oldChatId, newChatId));

        Assert.Equal(newChatId, Assert.Single(await GroupsAsync(cook))!["chatId"]!.GetValue<long>());
    }

    [Fact]
    public async Task AnotherCooksGroups_AreNotListed()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var other = await ApiSeed.SeedCookAsync(fixture.Services);
        await LinkGroupAsync(other, NextChatId(), "IT ofis");

        Assert.Empty(await GroupsAsync(cook));
        Assert.Single(await GroupsAsync(other));
    }

    private static long NextChatId() => Interlocked.Decrement(ref _nextChatId);

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Adds the bot through the cook's <c>startgroup</c> link: Telegram reports the membership and posts
    /// <c>/start@bot g_&lt;token&gt;</c> in the group.
    /// </summary>
    private async Task LinkGroupAsync(SeededCook cook, long chatId, string title, long? addedBy = null, string chatType = "supergroup")
    {
        await GroupLinkAsync(cook);
        var token = await ActiveGroupTokenAsync(fixture.Services, cook.CookId);
        var from = addedBy ?? cook.OwnerTelegramId;
        await DeliverAsync(cook, MyChatMember(cook.BotId, chatId, from, "left", "member", title, chatType));
        await DeliverAsync(cook, GroupText(chatId, from, $"/start@cook_{cook.BotId}_bot g_{token}", title, chatType));
    }

    private async Task<TelegramCall> SendAsync(SeededCook cook, JsonObject user, string text)
    {
        await DeliverAsync(cook, TelegramUpdates.Text(user, text));
        return (await Outbox.MessagesAsync(fixture.Factory, cook.BotId, user["id"]!.GetValue<long>())).Single();
    }

    private async Task DeliverAsync(SeededCook cook, JsonObject update)
    {
        using var client = fixture.CreateClient();
        using var response = await PostAsync(client, cook.BotId, cook.WebhookSecret, update, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private HttpClient CookClient(SeededCook cook) => fixture.CreateClient(fixture.Services.GetRequiredService<JwtIssuer>()
        .IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, [Roles.Customer, Roles.Cook]).Token);

    private async Task<JsonArray> GroupsAsync(SeededCook cook)
    {
        using var client = CookClient(cook);
        return (await client.GetFromJsonAsync<JsonArray>("/api/cook/groups", Ct))!;
    }

    private async Task<string> GroupLinkAsync(SeededCook cook)
    {
        using var client = CookClient(cook);
        return (await client.GetFromJsonAsync<JsonObject>("/api/cook/group-link", Ct))!["link"]!.GetValue<string>();
    }

    private async Task<string> RotateGroupLinkAsync(SeededCook cook)
    {
        using var client = CookClient(cook);
        using var response = await client.PostAsync("/api/cook/group-link/rotate", content: null, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["link"]!.GetValue<string>();
    }

    /// <summary>What the cook's own bot sent the cook (seeded with <c>cook_chat_access</c>).</summary>
    private Task<IReadOnlyList<TelegramCall>> CookMessagesAsync(SeededCook cook) =>
        Outbox.MessagesAsync(fixture.Factory, cook.BotId, cook.OwnerTelegramId);

    private Task<IReadOnlyList<TelegramCall>> PlatformMessagesAsync(long telegramId) =>
        Outbox.MessagesAsync(fixture.Factory, PlatformBotId(fixture.Services), telegramId);

    private async Task<int> EventCountAsync(long cookId, EventType type)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().Events.IgnoreQueryFilters()
            .CountAsync(e => e.CookId == cookId && e.Type == type, Ct);
    }
}
