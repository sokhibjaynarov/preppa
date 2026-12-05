using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Admin;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>
/// The admin panel's dashboard, cooks list and cook card ("Umumiy", "Faollik") of step 8: numbers by the SPEC metric
/// formulas, owner-only edits with audit, phones masked for support, and "bot removed" shown on the dashboard.
/// </summary>
public sealed class AdminPanelTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private async Task<HttpClient> AdminAsync(AdminRole role) => fixture.CreateClient(await AdminTokenAsync(Services, role));

    private JsonSerializerOptions Json => CustomerApi.Json(Services);

    // ---- Dashboard ----

    [Fact]
    public async Task Dashboard_KpisFollowTheMetricFormulas()
    {
        var plan = await PlanAsync(Services, monthlyPrice: 99_000, perOrderPrice: 500);
        var busy = await CookAsync(Services, status: CookStatus.Active, planId: plan);
        var idle = await CookAsync(Services, status: CookStatus.Trial);
        var churned = await CookAsync(Services, status: CookStatus.Churned);
        // Suspended and churned cooks are out of the platform totals, even with a menu still taking orders today.
        var suspended = await CookAsync(Services, status: CookStatus.Suspended);
        await MenuAsync(Services, suspended.CookId, Today, MenuStatus.Open, new SeedOrder("Bank", 50_000));
        await MenuAsync(Services, churned.CookId, Today, MenuStatus.Open, new SeedOrder("Bank", 20_000));
        await MenuAsync(Services, busy.CookId, Today, MenuStatus.Open, new SeedOrder("IT Park", 35_000), new SeedOrder("IT Park", 40_000), new SeedOrder("Bank", 10_000, Cancelled: true));
        await MenuAsync(Services, busy.CookId, Today.AddDays(-1), MenuStatus.Closed, new SeedOrder("IT Park", 30_000));
        await MenuAsync(Services, busy.CookId, Today.AddDays(-2), MenuStatus.Closed, new SeedOrder("IT Park", 30_000));
        await MenuAsync(Services, idle.CookId, Today, MenuStatus.Open);
        await RefreshAsync(Services);

        var dashboard = await BuildAsync([busy.CookId, idle.CookId, churned.CookId, suspended.CookId]);

        Assert.Equal(new DashboardKpis(
            ActiveToday: 1,
            ActiveWeek: 1,
            Cooks: 2,
            OrdersToday: 2,
            GmvToday: 75_000,
            Mrr: 99_000 + (500 * 4),
            Trials: 1,
            OverdueCooks: 0,
            OverdueAmount: 0), dashboard.Kpis);
        Assert.Equal(AdminDashboardEndpoints.ChartDays, dashboard.Days.Count);
        Assert.Equal(new PlatformDay(Today, 2, 75_000, 1), dashboard.Days[^1]);
        Assert.Equal(new PlatformDay(Today.AddDays(-1), 1, 30_000, 1), dashboard.Days[^2]);
    }

    [Fact]
    public async Task Dashboard_AttentionList_NoMenuTrialEndingOverdueBotRemovedAndErrors()
    {
        var noMenu = await CookAsync(Services, status: CookStatus.Active);
        var trial = await CookAsync(Services, status: CookStatus.Trial, trialEndsAt: DateTimeOffset.UtcNow.AddDays(2));
        var overdue = await CookAsync(Services, status: CookStatus.PastDue);
        var removed = await CookAsync(Services, status: CookStatus.Active);
        var noisy = await CookAsync(Services, status: CookStatus.Active);
        foreach (var cook in new[] { trial, overdue, removed, noisy })
        {
            await MenuAsync(Services, cook.CookId, Today, MenuStatus.Open, new SeedOrder("Ofis", 30_000));
            await MenuAsync(Services, cook.CookId, Today.AddDays(-1), MenuStatus.Closed, new SeedOrder("Ofis", 30_000));
        }

        var invoiceId = await ApiSeed.SeedInvoiceAsync(Services, overdue.CookId);
        await WithDbAsync(Services, async db =>
        {
            await db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).Where(invoice => invoice.Id == invoiceId)
                .ExecuteUpdateAsync(set => set.SetProperty(invoice => invoice.DueAt, DateTimeOffset.UtcNow.AddDays(-8)), Ct);
            db.TgGroups.Add(new TgGroup
            {
                CookId = removed.CookId,
                CookBotId = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).Where(bot => bot.CookId == removed.CookId).Select(bot => bot.Id).SingleAsync(Ct),
                ChatId = -100_000 - removed.CookId,
                Title = "IT Park guruhi",
                BotStatus = GroupBotStatus.Kicked,
                BotRemovedAt = DateTimeOffset.UtcNow.AddMinutes(-3),
            });
            db.BotErrors.AddRange(Enumerable.Range(0, 5).Select(_ => new BotError { CookId = noisy.CookId, BotId = noisy.BotId, Method = "sendMessage", ErrorCode = 400 }));
            await db.SaveChangesAsync(Ct);
        });
        await RefreshAsync(Services);

        using var client = await AdminAsync(AdminRole.Support);
        var dashboard = (await client.GetFromJsonAsync<DashboardResponse>("/api/admin/dashboard", Json, Ct))!;

        Assert.Contains(dashboard.Attention, item => item is { Kind: AttentionKind.NoMenu, Days: >= 2 } && item.CookId == noMenu.CookId);
        Assert.Contains(dashboard.Attention, item => item is { Kind: AttentionKind.TrialEnding, Days: 2 } && item.CookId == trial.CookId);
        Assert.Contains(dashboard.Attention, item => item is { Kind: AttentionKind.PaymentOverdue, Amount: 99_000 } && item.CookId == overdue.CookId);
        Assert.Contains(dashboard.Attention, item => item is { Kind: AttentionKind.BotRemoved, Group: "IT Park guruhi" } && item.CookId == removed.CookId);
        Assert.Contains(dashboard.Attention, item => item is { Kind: AttentionKind.Errors, Count: 5 } && item.CookId == noisy.CookId);
        Assert.DoesNotContain(dashboard.Attention, item => item.Kind == AttentionKind.NoMenu && item.CookId == trial.CookId);
    }

    [Fact]
    public async Task AdminApi_MiniAppTokenForbidden_AnonymousUnauthorized()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        using var anonymous = fixture.CreateClient();
        using var miniApp = Deadlines.DeadlineWorld.CookClient(fixture, cook);

        foreach (var path in new[] { "/api/admin/dashboard", "/api/admin/cooks", $"/api/admin/cooks/{cook.CookId}", $"/api/admin/cooks/{cook.CookId}/activity", "/api/admin/plans" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await miniApp.GetAsync(path, Ct)).StatusCode);
        }
    }

    // ---- Cooks list ----

    [Fact]
    public async Task CooksList_FiltersSearchAndSort()
    {
        // A letter prefix keeps this a name search even if the guid slice is all digits.
        var tag = "n" + Guid.NewGuid().ToString("N")[..8];
        var plan = await PlanAsync(Services, 99_000, 0);
        var malika = await CookAsync(Services, $"Malika {tag}", CookStatus.Active, planId: plan, source: "landing", phone: "+998901110011");
        var shoira = await CookAsync(Services, $"Shoira {tag}", CookStatus.Trial, source: "olx");
        await MenuAsync(Services, malika.CookId, Today, MenuStatus.Open, new SeedOrder("IT Park", 30_000), new SeedOrder("IT Park", 30_000));
        await RefreshAsync(Services);

        using var owner = await AdminAsync(AdminRole.Owner);
        var byName = await ListAsync(owner, $"q={tag}&sort=orders_7_days&dir=desc");
        Assert.Equal([malika.CookId, shoira.CookId], byName.Items.Select(item => item.Id));
        Assert.Equal(2, byName.Items[0].Orders7Days);
        Assert.Contains("landing", byName.Sources);

        Assert.Equal([shoira.CookId], (await ListAsync(owner, $"q={tag}&status=trial")).Items.Select(item => item.Id));
        Assert.Equal([malika.CookId], (await ListAsync(owner, $"q={tag}&planId={plan}")).Items.Select(item => item.Id));
        Assert.Equal([shoira.CookId], (await ListAsync(owner, $"q={tag}&source=olx")).Items.Select(item => item.Id));
        Assert.Equal([malika.CookId], (await ListAsync(owner, "q=901110011")).Items.Select(item => item.Id));
        Assert.Contains(shoira.CookId, (await ListAsync(owner, $"q={tag}&activity=at_risk")).Items.Select(item => item.Id));

        using var bad = await owner.GetAsync("/api/admin/cooks?status=sleeping", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task CooksList_AlphanumericQueryDoesNotMatchOtherPhonesByExtractedDigits()
    {
        // "xz998klm" is a name token whose digits "998" sit in every Uzbek +998… phone. A lettered
        // query must stay a name search, otherwise other tests' registered cooks leak into this list
        // (CI: expected [malika, shoira], actual [malika, 1, 2, 3, 4, …] when sorted by orders).
        const string token = "xz998klm";
        var named = await CookAsync(Services, $"Malika {token}");
        var phone = ApiSeed.NextPhone();
        var other = await CookAsync(Services, "Boshqa oshpaz", phone: phone);
        await RefreshAsync(Services);

        using var owner = await AdminAsync(AdminRole.Owner);
        Assert.Equal([named.CookId], (await ListAsync(owner, $"q={token}")).Items.Select(item => item.Id));
        Assert.Equal([named.CookId], (await ListAsync(owner, $"q={token}&sort=orders_7_days&dir=desc")).Items.Select(item => item.Id));
        // A phone-shaped query (digits only) still finds the other cook.
        Assert.Equal([other.CookId], (await ListAsync(owner, $"q={phone[4..]}")).Items.Select(item => item.Id));
    }

    [Fact]
    public async Task CooksList_SupportSeesMaskedPhones_AndCannotSearchByPhone()
    {
        var tag = "n" + Guid.NewGuid().ToString("N")[..8];
        var cook = await CookAsync(Services, $"Dilnoza {tag}", phone: "+998901234512");
        await RefreshAsync(Services);

        using var support = await AdminAsync(AdminRole.Support);
        var row = Assert.Single((await ListAsync(support, $"q={tag}")).Items);
        Assert.Equal("+998 90 *** ** 12", row.Phone);
        Assert.DoesNotContain((await ListAsync(support, "q=901234512")).Items, item => item.Id == cook.CookId);

        var card = (await support.GetFromJsonAsync<CookDetailResponse>($"/api/admin/cooks/{cook.CookId}", Json, Ct))!;
        Assert.Equal("+998 90 *** ** 12", card.Phone);

        using var owner = await AdminAsync(AdminRole.Owner);
        Assert.Equal("+998901234512", Assert.Single((await ListAsync(owner, $"q={tag}")).Items).Phone);
    }

    [Fact]
    public async Task CooksCsv_ExportIsAudited_PhonesMaskedForSupport()
    {
        var tag = "n" + Guid.NewGuid().ToString("N")[..8];
        await CookAsync(Services, $"=HYPERLINK {tag}", phone: "+998907654321", district: "Chilonzor, 5");
        var support = await SilentAdminAsync(Services, AdminRole.Support);
        using var client = fixture.CreateClient(AdminToken(Services, support, AdminRole.Support));

        using var response = await client.GetAsync($"/api/admin/cooks.csv?q={tag}", Ct);

        response.EnsureSuccessStatusCode();
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        var csv = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(Ct)).TrimStart('﻿');
        var lines = csv.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Contains($"'=HYPERLINK {tag}", lines[1]);
        Assert.Contains("+998 90 *** ** 21", lines[1]);
        Assert.Contains("\"Chilonzor, 5\"", lines[1]);
        Assert.DoesNotContain("+998907654321", csv);

        var audit = await WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => entry.ActorUserId == support.UserId && entry.Action == "cooks.csv_export").ToListAsync(Ct));
        var entry = Assert.Single(audit);
        Assert.Equal(AuditActorType.Support, entry.ActorType);
        Assert.Equal(1, JsonDocument.Parse(entry.After!).RootElement.GetProperty("rows").GetInt32());
    }

    // ---- Cook card: "Umumiy" ----

    [Fact]
    public async Task UpdateCook_OwnerChangesStatusPlanSourceNotes_WithAudit()
    {
        var cook = await CookAsync(Services, status: CookStatus.Trial);
        var plan = await PlanAsync(Services, 99_000, 0);
        using var owner = await AdminAsync(AdminRole.Owner);

        using var response = await owner.PutAsJsonAsync(
            $"/api/admin/cooks/{cook.CookId}", new { status = "active", planId = plan, source = "tanish", notes = "Har dushanba qo'ng'iroq" }, Json, Ct);

        response.EnsureSuccessStatusCode();
        var card = (await response.Content.ReadFromJsonAsync<CookDetailResponse>(Json, Ct))!;
        Assert.Equal((CookStatus.Active, plan, "tanish", "Har dushanba qo'ng'iroq"), (card.Status, card.PlanId, card.Source, card.Notes));
        var audit = await AuditAsync(cook.CookId, "cook.update");
        var entry = Assert.Single(audit);
        Assert.Equal(AuditActorType.Owner, entry.ActorType);
        Assert.Equal("trial", JsonDocument.Parse(entry.Before!).RootElement.GetProperty("status").GetString());
        Assert.Equal("active", JsonDocument.Parse(entry.After!).RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task UpdateCook_SupportForbidden_InvalidInputRejected()
    {
        var cook = await CookAsync(Services);
        using var support = await AdminAsync(AdminRole.Support);
        using var owner = await AdminAsync(AdminRole.Owner);

        using var forbidden = await support.PutAsJsonAsync($"/api/admin/cooks/{cook.CookId}", new { status = "suspended" }, Json, Ct);
        using var extend = await support.PostAsJsonAsync($"/api/admin/cooks/{cook.CookId}/extend-trial", new { days = 7 }, Json, Ct);
        using var badSource = await owner.PutAsJsonAsync($"/api/admin/cooks/{cook.CookId}", new { status = "trial", source = "Bad Source!" }, Json, Ct);
        using var missing = await owner.PutAsJsonAsync("/api/admin/cooks/999999999", new { status = "trial" }, Json, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, extend.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badSource.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Empty(await AuditAsync(cook.CookId, "cook.update"));
        Assert.Equal(CookStatus.Trial, await WithDbAsync(Services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Id == cook.CookId).Select(row => row.Status).SingleAsync(Ct)));
    }

    [Fact]
    public async Task ExtendTrial_AddsDaysToARunningTrial_WithAudit()
    {
        var end = DateTimeOffset.UtcNow.AddDays(2);
        var cook = await CookAsync(Services, status: CookStatus.Trial, trialEndsAt: end);
        using var owner = await AdminAsync(AdminRole.Owner);

        using var response = await owner.PostAsJsonAsync($"/api/admin/cooks/{cook.CookId}/extend-trial", new { days = 7 }, Json, Ct);
        using var tooLong = await owner.PostAsJsonAsync($"/api/admin/cooks/{cook.CookId}/extend-trial", new { days = 365 }, Json, Ct);

        response.EnsureSuccessStatusCode();
        var card = (await response.Content.ReadFromJsonAsync<CookDetailResponse>(Json, Ct))!;
        Assert.Equal(end.AddDays(7), card.TrialEndsAt!.Value, TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Single(await AuditAsync(cook.CookId, "cook.extend_trial"));
    }

    // Two owners extending the same trial at once: both extensions count (the cook row is locked first).
    [Fact]
    public async Task ExtendTrial_TwoAtOnce_BothCount()
    {
        var end = DateTimeOffset.UtcNow.AddDays(2);
        var cook = await CookAsync(Services, status: CookStatus.Trial, trialEndsAt: end);
        using var owner = await AdminAsync(AdminRole.Owner);

        Task<HttpResponseMessage> first, second;
        await using (var held = await HoldCookAsync(cook.CookId))
        {
            first = owner.PostAsJsonAsync($"/api/admin/cooks/{cook.CookId}/extend-trial", new { days = 7 }, Json, Ct);
            second = owner.PostAsJsonAsync($"/api/admin/cooks/{cook.CookId}/extend-trial", new { days = 7 }, Json, Ct);
            await Task.Delay(TimeSpan.FromSeconds(1), Ct);
            await held.CommitAsync();
        }

        (await first).EnsureSuccessStatusCode();
        (await second).EnsureSuccessStatusCode();
        var trialEndsAt = await WithDbAsync(Services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Id == cook.CookId).Select(row => row.TrialEndsAt).SingleAsync(Ct));
        Assert.Equal(end.AddDays(14), trialEndsAt!.Value, TimeSpan.FromSeconds(1));
        Assert.Equal(2, (await AuditAsync(cook.CookId, "cook.extend_trial")).Count);
    }

    /// <summary>The cook row locked by a transaction that changes nothing the test reads (both requests queue behind it).</summary>
    private async Task<UncommittedChange> HoldCookAsync(long cookId)
    {
        var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var transaction = await db.Database.BeginTransactionAsync(Ct);
        await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.Id == cookId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Notes, "held"), Ct);
        return new UncommittedChange(scope, transaction);
    }

    [Fact]
    public async Task Suspended_CookCannotPublish_ScheduledMenuReturnsToDraft()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var scheduled = await MenuAsync(Services, world.Cook.CookId, Today.AddDays(3), MenuStatus.Scheduled);
        var draft = await MenuAsync(Services, world.Cook.CookId, Today.AddDays(4), MenuStatus.Draft);
        await WithDbAsync(Services, db => db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.Id == draft || menu.Id == scheduled)
            .ExecuteUpdateAsync(set => set.SetProperty(menu => menu.DeadlineAt, DateTimeOffset.UtcNow.AddDays(5)), Ct));
        using var owner = await AdminAsync(AdminRole.Owner);

        using var suspend = await owner.PutAsJsonAsync($"/api/admin/cooks/{world.Cook.CookId}", new { status = "suspended" }, Json, Ct);
        suspend.EnsureSuccessStatusCode();

        using var cook = Deadlines.DeadlineWorld.CookClient(fixture, world.Cook);
        using var publish = await cook.PostAsJsonAsync($"/api/cook/menus/{draft}/publish", new { groupIds = Array.Empty<long>() }, Json, Ct);
        Assert.Equal(HttpStatusCode.Conflict, publish.StatusCode);
        Assert.Contains("cook_suspended", await publish.Content.ReadAsStringAsync(Ct));
        Assert.Equal(MenuStatus.Draft, await WithDbAsync(Services, db => db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.Id == scheduled).Select(menu => menu.Status).SingleAsync(Ct)));
    }

    // A suspend in progress (the cook row locked, the status not committed yet) holds a publish back until it
    // commits, so the publish sees "suspended" and is refused.
    [Fact]
    public async Task Suspend_InProgress_PublishWaitsAndIsRefused()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var draft = await MenuAsync(Services, world.Cook.CookId, Today.AddDays(4), MenuStatus.Draft);
        await WithDbAsync(Services, db => db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).Where(menu => menu.Id == draft)
            .ExecuteUpdateAsync(set => set.SetProperty(menu => menu.DeadlineAt, DateTimeOffset.UtcNow.AddDays(5)), Ct));
        using var cook = Deadlines.DeadlineWorld.CookClient(fixture, world.Cook);
        // The panel's first request writes last_active_at; done now, it does not wait on the lock below.
        (await cook.GetAsync("/api/cook/menus", Ct)).EnsureSuccessStatusCode();

        await using var suspend = await SuspendUncommittedAsync(world.Cook.CookId);
        var publish = cook.PostAsJsonAsync($"/api/cook/menus/{draft}/publish", new { groupIds = Array.Empty<long>() }, Json, Ct);
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        Assert.False(publish.IsCompleted);
        await suspend.CommitAsync();

        using var response = await publish;
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("cook_suspended", await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(MenuStatus.Draft, await MenuStatusAsync(draft));
    }

    // The same for a scheduled menu whose time comes during the suspend: it goes back to draft, never opens.
    [Fact]
    public async Task Suspend_InProgress_ScheduledMenuDueNow_WaitsAndGoesBackToDraft()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        var menuId = await MenuAsync(Services, cook.CookId, Today.AddDays(6), MenuStatus.Scheduled);
        await WithDbAsync(Services, db => db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).Where(menu => menu.Id == menuId)
            .ExecuteUpdateAsync(set => set.SetProperty(menu => menu.DeadlineAt, DateTimeOffset.UtcNow.AddDays(6)), Ct));

        await using var suspend = await SuspendUncommittedAsync(cook.CookId);
        // Due only now, while the suspend holds the cook: the shared host's publisher may also try it, and waits too.
        await WithDbAsync(Services, db => db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).Where(menu => menu.Id == menuId)
            .ExecuteUpdateAsync(set => set.SetProperty(menu => menu.PublishAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct));
        var open = Task.Run(async () =>
        {
            await using var scope = Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<Oshpazim.Api.Telegram.MenuPosts.MenuPostSender>().OpenScheduledAsync(menuId, Ct);
        }, Ct);
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        Assert.False(open.IsCompleted);
        await suspend.CommitAsync();

        await open;
        Assert.Equal(MenuStatus.Draft, await MenuStatusAsync(menuId));
    }

    private Task<MenuStatus> MenuStatusAsync(long menuId) =>
        WithDbAsync(Services, db => db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.Id == menuId).Select(menu => menu.Status).SingleAsync(Ct));

    /// <summary>An owner's suspend caught mid-way: the cook row updated (and so locked) in a transaction not committed yet.</summary>
    private async Task<UncommittedChange> SuspendUncommittedAsync(long cookId)
    {
        var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var transaction = await db.Database.BeginTransactionAsync(Ct);
        await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(cook => cook.Id == cookId)
            .ExecuteUpdateAsync(set => set.SetProperty(cook => cook.Status, CookStatus.Suspended), Ct);
        return new UncommittedChange(scope, transaction);
    }

    private sealed class UncommittedChange(AsyncServiceScope scope, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction) : IAsyncDisposable
    {
        public Task CommitAsync() => transaction.CommitAsync(TestContext.Current.CancellationToken);

        public async ValueTask DisposeAsync()
        {
            await transaction.DisposeAsync();
            await scope.DisposeAsync();
        }
    }

    [Fact]
    public async Task Suspended_ScheduledMenuDueNow_NotOpened_CookTold()
    {
        var cook = await CookAsync(Services, status: CookStatus.Suspended);
        var menuId = await MenuAsync(Services, cook.CookId, Today.AddDays(6), MenuStatus.Scheduled);
        await WithDbAsync(Services, db => db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).Where(menu => menu.Id == menuId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(menu => menu.PublishAt, DateTimeOffset.UtcNow.AddMinutes(-1))
                .SetProperty(menu => menu.DeadlineAt, DateTimeOffset.UtcNow.AddDays(6)), Ct));

        await using (var scope = Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<Oshpazim.Api.Telegram.MenuPosts.MenuPostSender>().OpenScheduledAsync(menuId, Ct);
        }

        Assert.Equal(MenuStatus.Draft, await WithDbAsync(Services, db => db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.Id == menuId).Select(menu => menu.Status).SingleAsync(Ct)));
        var messages = await Telegram.Outbox.MessagesAsync(fixture.Factory, Telegram.TelegramUpdates.PlatformBotId(Services), cook.OwnerTelegramId);
        Assert.Contains(messages, call => call.Field("text")!.Contains("hisobingiz to'xtatilgan", StringComparison.Ordinal));
    }

    // ---- Cook card: "Faollik" ----

    [Fact]
    public async Task Activity_ThirtyDays_ByMenuDate_CancelledExcluded()
    {
        var cook = await CookAsync(Services);
        await MenuAsync(Services, cook.CookId, Today, MenuStatus.Open,
            new SeedOrder("IT Park", 60_000, "Osh", 2), new SeedOrder("Bank", 32_000, "Lag'mon"), new SeedOrder("Bank", 99_000, "Manti", 3, Cancelled: true));
        await MenuAsync(Services, cook.CookId, Today.AddDays(-3), MenuStatus.Closed, new SeedOrder("IT Park", 30_000, "Osh"));
        await MenuAsync(Services, cook.CookId, Today.AddDays(-40), MenuStatus.Closed, new SeedOrder("IT Park", 270_000, "Osh", 9));
        await RefreshAsync(Services);
        using var support = await AdminAsync(AdminRole.Support);

        var activity = (await support.GetFromJsonAsync<CookActivityResponse>($"/api/admin/cooks/{cook.CookId}/activity", Json, Ct))!;

        Assert.Equal(30, activity.Days.Count);
        Assert.Equal(new ActivityDay(Today, 2, 92_000, true, true), activity.Days[^1]);
        Assert.Equal((3L, 122_000L, 40_666L, 3L), (activity.Orders, activity.Gmv, activity.AverageCheck, activity.UniqueCustomers));
        Assert.Equal([Today, Today.AddDays(-3)], activity.Menus.Select(menu => menu.Date));
        Assert.Equal([new TopDish("Osh", 3, 90_000), new TopDish("Lag'mon", 1, 32_000)], activity.TopDishes);
    }

    // ---- last_active_at ----

    [Fact]
    public async Task CookPanelUse_SetsLastActiveAt_AtMostOncePerFiveMinutes()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        using var client = Deadlines.DeadlineWorld.CookClient(fixture, cook);

        (await client.GetAsync("/api/cook/settings", Ct)).EnsureSuccessStatusCode();
        var first = await LastActiveAsync(cook.CookId);
        (await client.GetAsync("/api/cook/settings", Ct)).EnsureSuccessStatusCode();
        await WithDbAsync(Services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.Id == cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.LastActiveAt, first!.Value.AddMinutes(-1)), Ct));
        (await client.GetAsync("/api/cook/settings", Ct)).EnsureSuccessStatusCode();

        Assert.NotNull(first);
        Assert.Equal(first!.Value.AddMinutes(-1), await LastActiveAsync(cook.CookId)); // within 5 minutes: not written again
    }

    private Task<DateTimeOffset?> LastActiveAsync(long cookId) =>
        WithDbAsync(Services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.Id == cookId).Select(row => row.LastActiveAt).SingleAsync(Ct));

    private Task<List<AuditLogEntry>> AuditAsync(long cookId, string action)
    {
        var id = cookId.ToString(CultureInfo.InvariantCulture);
        return WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => entry.EntityId == id && entry.Entity == "cooks" && entry.Action == action).ToListAsync(Ct));
    }

    private async Task<CookListResponse> ListAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<CookListResponse>("/api/admin/cooks?" + query, Json, Ct))!;

    private async Task<DashboardResponse> BuildAsync(long[] cookIds)
    {
        await using var scope = Services.CreateAsyncScope();
        return await AdminDashboardEndpoints.BuildAsync(
            scope.ServiceProvider.GetRequiredService<PlatformStats>(), scope.ServiceProvider.GetRequiredService<OshpazimDbContext>(), cookIds, Ct);
    }
}
