using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Admin;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Seed;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Tests.Shared;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Owner;

/// <summary>
/// Step 14, Task 6: the cook card's "Bot va guruhlar" tab (support reads too), the stored webhook check and the owner's
/// "Tokenni yangilash" (owner only, audited, no token anywhere).
/// </summary>
public sealed class AdminCookBotTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private JsonSerializerOptions Json => CustomerApi.Json(Services);

    private async Task<HttpClient> AdminAsync(AdminRole role) => fixture.CreateClient(await AdminTokenAsync(Services, role));

    private Task<List<AuditLogEntry>> AuditAsync(long cookId) =>
        WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => entry.CookId == cookId && entry.Action == "bot.token_refresh").AsNoTracking().ToListAsync(Ct));

    [Fact]
    public async Task BotTab_ShowsGroupsAndLastPost()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        var botRowId = await WithDbAsync(Services, db => db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
            .Where(bot => bot.CookId == cook.CookId).Select(bot => bot.Id).SingleAsync(Ct));
        var oldMenu = await MenuAsync(Services, cook.CookId, Today.AddDays(-2));
        var newMenu = await MenuAsync(Services, cook.CookId, Today.AddDays(-1));
        var postedAt = DateTimeOffset.UtcNow.AddHours(-3);
        await WithDbAsync(Services, async db =>
        {
            db.CookBotSetupSteps.AddRange(
                new CookBotSetupStep { CookId = cook.CookId, CookBotId = botRowId, Kind = BotSetupStepKind.Webhook, DoneAt = DateTimeOffset.UtcNow },
                new CookBotSetupStep { CookId = cook.CookId, CookBotId = botRowId, Kind = BotSetupStepKind.Photo, LastError = "400 PHOTO_INVALID" });
            var group = new TgGroup
            {
                CookId = cook.CookId, CookBotId = botRowId, ChatId = -200_000 - cook.CookId, Title = "IT Park guruhi",
                MemberCount = 42, BotStatus = GroupBotStatus.Kicked, BotRemovedAt = DateTimeOffset.UtcNow.AddMinutes(-3),
            };
            var quiet = new TgGroup { CookId = cook.CookId, CookBotId = botRowId, ChatId = -300_000 - cook.CookId, Title = "Yangi guruh", BotStatus = GroupBotStatus.Member };
            var first = new Address { CookId = cook.CookId, Name = "A", Kind = AddressKind.Shared, Lat = 41.3, Lng = 69.2 };
            var second = new Address { CookId = cook.CookId, Name = "B", Kind = AddressKind.Shared, Lat = 41.3, Lng = 69.2 };
            db.TgGroups.AddRange(group, quiet);
            db.Addresses.AddRange(first, second);
            await db.SaveChangesAsync(Ct);
            db.GroupAddresses.AddRange(
                new GroupAddress { CookId = cook.CookId, GroupId = group.Id, AddressId = first.Id },
                new GroupAddress { CookId = cook.CookId, GroupId = group.Id, AddressId = second.Id });
            db.MenuPosts.AddRange(
                new MenuPost { CookId = cook.CookId, MenuId = oldMenu, GroupId = group.Id, Status = MenuPostStatus.Failed, Error = "old error" },
                new MenuPost { CookId = cook.CookId, MenuId = newMenu, GroupId = group.Id, Status = MenuPostStatus.Posted, MessageId = 5, PostedAt = postedAt });
            await db.SaveChangesAsync(Ct);
            await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).Where(bot => bot.Id == botRowId)
                .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.HasMainWebApp, true), Ct);
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO webhook_checks (bot_id, cook_id, checked_at, pending_update_count, url_matches)
                VALUES ({cook.BotId}, {cook.CookId}, {DateTimeOffset.UtcNow}, 4, true)
                """, Ct);
        });

        using var support = await AdminAsync(AdminRole.Support);
        using var response = await support.GetAsync($"/api/admin/cooks/{cook.CookId}/bot", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync(Ct);
        var body = JsonSerializer.Deserialize<CookBotResponse>(text, Json)!;
        Assert.Equal($"cook_{cook.BotId}_bot", body.Bot!.Username);
        Assert.Equal(CookBotStatus.Active, body.Bot.Status);
        Assert.True(body.Bot.HasMainWebApp);
        Assert.Equal(4, body.Bot.Webhook!.PendingUpdateCount);
        Assert.True(body.Bot.Webhook.UrlMatches);
        Assert.Contains(body.Bot.SetupSteps, step => step is { Kind: BotSetupStepKind.Webhook, Done: true, LastError: null });
        Assert.Contains(body.Bot.SetupSteps, step => step is { Kind: BotSetupStepKind.Photo, Done: false, LastError: "400 PHOTO_INVALID" });

        var kicked = Assert.Single(body.Groups, row => row.Title == "IT Park guruhi");
        Assert.Equal(42, kicked.MemberCount);
        Assert.Equal(GroupBotStatus.Kicked, kicked.BotStatus);
        Assert.NotNull(kicked.BotRemovedAt);
        Assert.Equal(2, kicked.AddressCount);
        Assert.Equal(MenuPostStatus.Posted, kicked.LastPost!.Status);
        Assert.Equal(postedAt, kicked.LastPost.PostedAt!.Value, TimeSpan.FromSeconds(1));
        var quietGroup = Assert.Single(body.Groups, row => row.Title == "Yangi guruh");
        Assert.Equal(0, quietGroup.AddressCount);
        Assert.Null(quietGroup.LastPost);

        // Neither the token nor the webhook secret is ever part of the answer.
        Assert.DoesNotContain(cook.BotToken, text, StringComparison.Ordinal);
        Assert.DoesNotContain(cook.WebhookSecret, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BotTab_CookWithoutBot_HasNullBotAndNoGroups_UnknownCookIs404()
    {
        var owner = await ApiSeed.SeedCookAsync(Services);
        await WithDbAsync(Services, db => db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
            .Where(bot => bot.CookId == owner.CookId).ExecuteDeleteAsync(Ct));
        using var client = await AdminAsync(AdminRole.Support);

        var body = (await client.GetFromJsonAsync<CookBotResponse>($"/api/admin/cooks/{owner.CookId}/bot", Json, Ct))!;

        Assert.Null(body.Bot);
        Assert.Empty(body.Groups);
        using var missing = await client.GetAsync("/api/admin/cooks/999999999/bot", Ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task RefreshToken_FetchesTokenAndReopensWebhook()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        var newToken = ApiSeed.NewBotToken(cook.BotId);
        fixture.Factory.Telegram.SetManagedBotToken(cook.BotId, newToken);
        using var owner = await AdminAsync(AdminRole.Owner);

        using var response = await owner.PostAsync($"/api/admin/cooks/{cook.CookId}/bot/refresh-token", null, Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.DoesNotContain(newToken, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var row = await WithDbAsync(Services, db => db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(bot => bot.BotId == cook.BotId, Ct));
        Assert.Equal(newToken, ManagedBotTests.Unprotect(Services, row));
        var step = await WithDbAsync(Services, db => db.CookBotSetupSteps.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(step => step.CookBotId == row.Id && step.Kind == BotSetupStepKind.Webhook, Ct));
        Assert.Equal(0, step.Attempts);

        // The provisioning worker applies the webhook again with the new token.
        var webhook = await fixture.Factory.Telegram.WaitForAsync(call => call.BotId == cook.BotId && call.Method == "setWebhook");
        Assert.Equal(newToken, webhook.Token);

        var audit = Assert.Single(await AuditAsync(cook.CookId));
        Assert.Equal(AuditActorType.Owner, audit.ActorType);
        Assert.Equal("cook_bot", audit.Entity);
        Assert.Equal(row.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), audit.EntityId);
        string[] secrets = [newToken, newToken[(newToken.IndexOf(':', StringComparison.Ordinal) + 1)..], cook.BotToken];
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, audit.Before ?? "", StringComparison.Ordinal);
            Assert.DoesNotContain(secret, audit.After ?? "", StringComparison.Ordinal);
            Assert.DoesNotContain(fixture.Logs.Entries, entry => entry.Contains(secret, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task RefreshToken_TelegramRefuses_Is502WithoutChange_NoBotIs404()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        fixture.Factory.Telegram.Enqueue(
            TelegramUpdates.PlatformBotId(Services), "getManagedBotToken", call => call.Field("user_id") == cook.BotId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            FakeTelegramResponse.Error(400, "Bad Request: bot not managed"));
        using var owner = await AdminAsync(AdminRole.Owner);

        using var refused = await owner.PostAsync($"/api/admin/cooks/{cook.CookId}/bot/refresh-token", null, Ct);

        Assert.Equal(HttpStatusCode.BadGateway, refused.StatusCode);
        var row = await WithDbAsync(Services, db => db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(bot => bot.BotId == cook.BotId, Ct));
        Assert.Equal(cook.BotToken, ManagedBotTests.Unprotect(Services, row));
        Assert.Empty(await AuditAsync(cook.CookId));

        await WithDbAsync(Services, db => db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
            .Where(bot => bot.CookId == cook.CookId).ExecuteDeleteAsync(Ct));
        using var none = await owner.PostAsync($"/api/admin/cooks/{cook.CookId}/bot/refresh-token", null, Ct);
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
    }

    [Theory]
    [InlineData(CookBotStatus.TokenRevoked, HttpStatusCode.Accepted, CookBotStatus.Active)]
    [InlineData(CookBotStatus.Disabled, HttpStatusCode.NotFound, CookBotStatus.Disabled)] // taken off the cook ("Botni uzish")
    public async Task RefreshToken_ReactivatesOnlyARevokedBot(CookBotStatus before, HttpStatusCode answer, CookBotStatus after)
    {
        var cook = await ApiSeed.SeedCookAsync(Services, status: before);
        fixture.Factory.Telegram.SetManagedBotToken(cook.BotId, ApiSeed.NewBotToken(cook.BotId));
        using var owner = await AdminAsync(AdminRole.Owner);

        using var response = await owner.PostAsync($"/api/admin/cooks/{cook.CookId}/bot/refresh-token", null, Ct);

        Assert.Equal(answer, response.StatusCode);
        var status = await WithDbAsync(Services, db => db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
            .Where(bot => bot.BotId == cook.BotId).Select(bot => bot.Status).SingleAsync(Ct));
        Assert.Equal(after, status);
    }

    [Fact]
    public async Task BotTab_SameTitleGroups_HaveDistinctIds()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        var botRowId = await WithDbAsync(Services, db => db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
            .Where(bot => bot.CookId == cook.CookId).Select(bot => bot.Id).SingleAsync(Ct));
        await WithDbAsync(Services, async db =>
        {
            db.TgGroups.AddRange(
                new TgGroup { CookId = cook.CookId, CookBotId = botRowId, ChatId = -400_000 - cook.CookId, Title = "Bir xil", BotStatus = GroupBotStatus.Member },
                new TgGroup { CookId = cook.CookId, CookBotId = botRowId, ChatId = -500_000 - cook.CookId, Title = "Bir xil", BotStatus = GroupBotStatus.Member });
            return await db.SaveChangesAsync(Ct);
        });
        using var client = await AdminAsync(AdminRole.Support);

        var body = (await client.GetFromJsonAsync<CookBotResponse>($"/api/admin/cooks/{cook.CookId}/bot", Json, Ct))!;

        Assert.Equal(2, body.Groups.Count);
        Assert.NotEqual(body.Groups[0].Id, body.Groups[1].Id);
        Assert.All(body.Groups, group => Assert.True(group.Id > 0));
    }
    [Fact]
    public async Task Support_CannotRefresh()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        using var support = await AdminAsync(AdminRole.Support);

        using var response = await support.PostAsync($"/api/admin/cooks/{cook.CookId}/bot/refresh-token", null, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await AuditAsync(cook.CookId));
    }
}
