using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Auth;
using Preppa.Api.Telegram;
using Preppa.Api.Tests.Auth;
using Preppa.Api.Tests.Impersonation;
using Preppa.Api.Tests.Seed;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain.Analytics;
using Preppa.Domain.Finance;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Tests.Shared;
using static Preppa.Api.Tests.Admin.HandoverSeed;
using static Preppa.Api.Tests.Owner.StatsSeed;
using static Preppa.Api.Tests.Telegram.TelegramUpdates;

namespace Preppa.Api.Tests.Admin;

/// <summary>
/// Cook handover PR3, "Egasini bo'shatish" (docs/superpowers/specs/2026-12-10-cook-handover.md §4 "Mavjud oshpazni
/// o'tkazish", §6, §11 variant A, §13a.6): the owner takes a cook away from its Telegram user, keeping the bot, the
/// customers and the orders; the cook is handed over again with an ordinary <c>h_</c> link, and the old owner's
/// tokens stop working at their next request. Acceptance reads the trial setting, so the class shares
/// <see cref="Billing.BillingCollection"/>.
/// </summary>
[Collection(Billing.BillingCollection.Name)]
public sealed class ReleaseOwnerTests(ApiPostgresFixture fixture)
{
    private const string Reason = "Ixlos boshqa oshpazga o'tadi";

    private IServiceProvider Services => fixture.Services;

    private static string Template(string key)
    {
        Assert.True(DefaultTemplates.TryGet(key, Language.Uz, out var text), key);
        return text;
    }

    private async Task<HttpResponseMessage> ReleaseAsync(long cookId, string? reason = Reason, string? token = null)
    {
        using var client = fixture.CreateClient(token ?? await OwnerTokenAsync(Services));
        return await client.PostAsJsonAsync($"/api/admin/cooks/{cookId}/release-owner", new { reason }, Ct);
    }

    private async Task<SeededCook> ReleasedCookAsync()
    {
        var cook = await ApiSeed.SeedCookAsync(Services, cookChatAccess: true);
        using var response = await ReleaseAsync(cook.CookId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return cook;
    }

    private async Task DeliverPlatformAsync(JsonObject update)
    {
        using var client = fixture.CreateClient();
        using var response = await PostAsync(client, PlatformBotId(Services), PlatformSecret(Services), update, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task AcceptAsync(JsonObject user, HandoverLink link)
    {
        await DeliverPlatformAsync(Text(user, "/start h_" + link.Token));
        await DeliverPlatformAsync(Contact(user, user["id"]!.GetValue<long>(), Phone().TrimStart('+')));
    }

    private Task<bool> ChatAccessAsync(long botId) =>
        WithDbAsync(Services, db => db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
            .Where(bot => bot.BotId == botId).Select(bot => bot.CookChatAccess).SingleAsync(Ct));

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        return body.Length == 0 ? null : JsonNode.Parse(body)?["code"]?.GetValue<string>();
    }

    [Fact]
    public async Task ReleaseOwner_AsOwner_NullsOwner_TurnsOffCookChatAccess_AuditsBeforeAfterAndReason()
    {
        var cook = await ApiSeed.SeedCookAsync(Services, cookChatAccess: true);
        // A parameter, not SQL text: the shared host's logs must never show a card number (BillingSettingsTests).
        const string card = """{"card_number":"9860000000000017","card_holder":"OLD OWNER"}""";
        await WithDbAsync(Services, db => db.Database.ExecuteSqlAsync(
            $"UPDATE cooks SET phone = '+998901112233', payment_details = {card}::jsonb WHERE id = {cook.CookId}", Ct));

        using var response = await ReleaseAsync(cook.CookId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["hasOwner"]!.GetValue<bool>());
        var released = await CookAsync(Services, cook.CookId);
        Assert.Null(released.OwnerUserId);
        Assert.Null(released.Phone);
        Assert.Null(released.PaymentDetails);
        Assert.False(await ChatAccessAsync(cook.BotId));
        var changed = Assert.Single(await AuditAsync(Services, cook.CookId, "cook.owner_changed"));
        Assert.Equal(Reason, changed.Reason);
        Assert.Equal(cook.OwnerUserId, JsonNode.Parse(changed.Before!)!["owner_user_id"]!.GetValue<long>());
        Assert.Null(JsonNode.Parse(changed.After!)!["owner_user_id"]);
        Assert.True(JsonNode.Parse(changed.After!)!["payment_details_cleared"]!.GetValue<bool>());
        Assert.DoesNotContain("9860", changed.Before + changed.After, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ab")]
    public async Task ReleaseOwner_WithoutAReason_Gets400_AndChangesNothing(string? reason)
    {
        var cook = await ApiSeed.SeedCookAsync(Services);

        using var response = await ReleaseAsync(cook.CookId, reason);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(cook.OwnerUserId, (await CookAsync(Services, cook.CookId)).OwnerUserId);
    }

    [Fact]
    public async Task ReleaseOwner_AsSupport_Gets403()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var support = await SilentAdminAsync(Services, AdminRole.Support);
        var token = Services.GetRequiredService<JwtIssuer>().IssueAdmin(support.UserId, support.TelegramId, Roles.Support).Token;

        using var response = await ReleaseAsync(cook.CookId, token: token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(cook.OwnerUserId, (await CookAsync(Services, cook.CookId)).OwnerUserId);
    }

    [Fact]
    public async Task ReleaseOwner_OnAnOwnerlessCook_Gets409_AndAnUnknownCook404()
    {
        var ownerless = await OwnerlessCookAsync(fixture);

        using var conflict = await ReleaseAsync(ownerless.Id);
        using var missing = await ReleaseAsync(long.MaxValue - 7);

        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("cook_has_no_owner", await CodeAsync(conflict));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    /// <summary>
    /// An unpaid invoice is the leaving owner's: it is closed (paid or cancelled) before the cook goes to somebody else,
    /// or its reminders and "past_due" would reach the new owner.
    /// </summary>
    [Theory]
    [InlineData(5, 1)]
    [InlineData(-5, 2)]
    public async Task ReleaseOwner_WithUnpaidInvoices_Gets409WithTheirCount_AndChangesNothing(int dueInDays, int invoices)
    {
        var cook = await ApiSeed.SeedCookAsync(Services, cookChatAccess: true);
        for (var month = 1; month <= invoices; month++)
        {
            await Billing.BillingSeed.InvoiceAsync(Services, cook.CookId, new DateOnly(2026, month, 1), DateTimeOffset.UtcNow.AddDays(dueInDays));
        }

        using var response = await ReleaseAsync(cook.CookId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal("open_invoices", problem["title"]!.GetValue<string>()); // the admin panel reads the code from the title
        Assert.Equal("open_invoices", problem["code"]!.GetValue<string>());
        Assert.Equal(invoices, problem["count"]!.GetValue<int>());
        Assert.Equal(cook.OwnerUserId, (await CookAsync(Services, cook.CookId)).OwnerUserId);
        Assert.True(await ChatAccessAsync(cook.BotId));
        Assert.Empty(await AuditAsync(Services, cook.CookId, "cook.owner_changed"));
    }

    [Fact]
    public async Task ReleaseOwner_WithOnlyClosedInvoices_ReleasesTheCook()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var due = DateTimeOffset.UtcNow.AddDays(-5);
        await Billing.BillingSeed.InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 1, 1), due, status: InvoiceStatus.Paid);
        await Billing.BillingSeed.InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 2, 1), due, status: InvoiceStatus.Cancelled);
        // Another cook's open invoice says nothing about this one.
        var other = await ApiSeed.SeedCookAsync(Services);
        await Billing.BillingSeed.InvoiceAsync(Services, other.CookId, new DateOnly(2026, 1, 1), due);

        using var response = await ReleaseAsync(cook.CookId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null((await CookAsync(Services, cook.CookId)).OwnerUserId);
    }

    /// <summary>The invoice generator holds the cook row <c>FOR UPDATE</c> while it writes: a release in that moment waits for it.</summary>
    [Fact]
    public async Task ReleaseOwner_WhileAnInvoiceIsBeingWritten_WaitsAndIsRefused()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        await using var writing = await db.Database.BeginTransactionAsync(Ct);
        var pid = await db.Database.SqlQuery<int>($"SELECT pg_backend_pid() AS \"Value\"").SingleAsync(Ct);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM cooks WHERE id = {cook.CookId} FOR UPDATE", Ct);
        db.Invoices.Add(new Invoice
        {
            CookId = cook.CookId,
            PeriodStart = new DateOnly(2026, 11, 1),
            PeriodEnd = new DateOnly(2026, 12, 1),
            Amount = 150_000,
            MonthlyPrice = 150_000,
            DueAt = DateTimeOffset.UtcNow.AddDays(7),
            Status = InvoiceStatus.Pending,
        });
        await db.SaveChangesAsync(Ct);

        var release = ReleaseAsync(cook.CookId);
        await WaitUntilBlockedByAsync(pid, release);
        await writing.CommitAsync(Ct);

        using var response = await release;
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("open_invoices", await CodeAsync(response));
        Assert.Equal(cook.OwnerUserId, (await CookAsync(Services, cook.CookId)).OwnerUserId);
    }

    /// <summary>Returns once a session waits for the locks of <paramref name="pid"/>; fails when the request answers first.</summary>
    private async Task WaitUntilBlockedByAsync(int pid, Task<HttpResponseMessage> request)
    {
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < TimeSpan.FromSeconds(10))
        {
            Assert.False(request.IsCompleted, "The release did not wait for the invoice being written.");
            var blocked = await WithDbAsync(Services, db => db.Database
                .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE {pid} = ANY(pg_blocking_pids(pid))").SingleAsync(Ct));
            if (blocked > 0)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), Ct);
        }

        Assert.Fail("The release did not reach the cook row within 10 s.");
    }

    [Fact]
    public async Task ReleaseOwner_KeepsTheBotMenusOrdersAndCustomers()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        await ApiSeed.SeedCookDataAsync(Services, cook.CookId);

        Task<int[]> CountsAsync() => WithDbAsync(Services, async db => new[]
        {
            await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).CountAsync(row => row.CookId == cook.CookId, Ct),
            await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).CountAsync(row => row.CookId == cook.CookId, Ct),
            await db.Orders.IgnoreQueryFilters([TenantFilter.Name]).CountAsync(row => row.CookId == cook.CookId, Ct),
            await db.CookCustomers.IgnoreQueryFilters([TenantFilter.Name]).CountAsync(row => row.CookId == cook.CookId, Ct),
        });
        var before = await CountsAsync();

        using var response = await ReleaseAsync(cook.CookId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(before, await CountsAsync());
        Assert.All(before, count => Assert.True(count > 0));
    }

    [Fact]
    public async Task ReleaseOwner_RevokesLiveCourierLinks()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var data = await ApiSeed.SeedCookDataAsync(Services, cook.CookId);
        var linkId = await WithDbAsync(Services, async db =>
        {
            var link = new Domain.Delivery.CourierLink
            {
                CookId = cook.CookId,
                MenuId = data.MenuId,
                CourierName = "Jasur",
                Token = Guid.NewGuid().ToString("N"),
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(12),
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.CourierLinks.Add(link);
            await db.SaveChangesAsync(Ct);
            return link.Id;
        });

        using var response = await ReleaseAsync(cook.CookId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var revoked = await WithDbAsync(Services, db => db.CourierLinks.IgnoreQueryFilters([TenantFilter.Name])
            .SingleAsync(link => link.Id == linkId, Ct));
        Assert.Null(revoked.Token);
        Assert.NotNull(revoked.RevokedAt);
        var changed = Assert.Single(await AuditAsync(Services, cook.CookId, "cook.owner_changed"));
        Assert.Equal(1, JsonNode.Parse(changed.After!)!["courier_links_revoked"]!.GetValue<int>());
    }

    [Fact]
    public async Task AfterRelease_TheOwnersNotice_NamesTheBot_WithoutACreateBotButton()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var cook = await ReleasedCookAsync();
        var name = (await CookAsync(Services, cook.CookId)).DisplayName;
        var person = User(ApiSeed.NextTelegramId(), "Dilnoza");

        await AcceptAsync(person, await LinkAsync(fixture, cook.CookId));

        var notice = (await Outbox.MessagesAsync(fixture.Factory, PlatformBotId(Services), owner.TelegramId))
            .Single(message => message.Field("text")!.Contains(name, StringComparison.Ordinal));
        Assert.StartsWith(Template("owner.cook_handover_accepted_with_bot").Split('{')[0], notice.Field("text"), StringComparison.Ordinal);
        Assert.Contains($"@cook_{cook.BotId}_bot", notice.Field("text"), StringComparison.Ordinal);
        Assert.DoesNotContain("newbot", notice.Json("reply_markup")!.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReleaseOwner_ClearsTheOldOwnersCookCommandsInTheCooksBot()
    {
        var cook = await ReleasedCookAsync();

        var cleared = await WithDbAsync(Services, db => db.OutboxMessages.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.BotId == cook.BotId && row.ChatId == cook.OwnerTelegramId && row.Method == "setMyCommands")
            .Select(row => row.Payload).ToListAsync(Ct));

        Assert.Empty(JsonNode.Parse(Assert.Single(cleared)!)!["commands"]!.AsArray());
    }

    [Fact]
    public async Task AfterRelease_AHandoverLink_GivesTheCookToANewPerson_KeepingItsTrial_WithoutABotRequestOrRegistrationEvent()
    {
        var cook = await ReleasedCookAsync();
        var trialBefore = (await CookAsync(Services, cook.CookId)).TrialEndsAt;
        var link = await LinkAsync(fixture, cook.CookId);
        var person = User(ApiSeed.NextTelegramId(), "Dilnoza");

        await AcceptAsync(person, link);

        var taken = await CookAsync(Services, cook.CookId);
        Assert.Equal(await UserIdAsync(Services, person["id"]!.GetValue<long>()), taken.OwnerUserId);
        Assert.Equal(trialBefore, taken.TrialEndsAt);
        Assert.Empty(await WithDbAsync(Services, db => db.BotCreationRequests.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.CookId == cook.CookId).ToListAsync(Ct)));
        Assert.Equal(0, await WithDbAsync(Services, db => db.Events.IgnoreQueryFilters([TenantFilter.Name])
            .CountAsync(row => row.CookId == cook.CookId && row.Type == EventType.CookRegistered, Ct)));

        var done = (await Outbox.MessagesAsync(fixture.Factory, PlatformBotId(Services), person["id"]!.GetValue<long>()))[^1];
        Assert.StartsWith(Template("platform.handover_done_with_bot").Split('{')[0], done.Field("text"), StringComparison.Ordinal);
        Assert.Contains($"@cook_{cook.BotId}_bot", done.Field("text"), StringComparison.Ordinal);
        var button = done.Json("reply_markup")!["inline_keyboard"]![0]![0]!;
        Assert.Equal(CookMessenger.StartLink($"cook_{cook.BotId}_bot"), button["url"]!.GetValue<string>());
    }

    [Fact]
    public async Task AfterRelease_TheNewOwnersStartInTheCooksBot_TurnsCookChatAccessOn()
    {
        var cook = await ReleasedCookAsync();
        var link = await LinkAsync(fixture, cook.CookId);
        var person = User(ApiSeed.NextTelegramId(), "Dilnoza");
        await AcceptAsync(person, link);

        using var client = fixture.CreateClient();
        using var response = await PostAsync(client, cook.BotId, cook.WebhookSecret, Text(person, "/start"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(await ChatAccessAsync(cook.BotId));
    }

    [Fact]
    public async Task AfterRelease_TheOldOwnersStart_DoesNotTurnCookChatAccessOn()
    {
        var cook = await ReleasedCookAsync();

        using var client = fixture.CreateClient();
        using var response = await PostAsync(client, cook.BotId, cook.WebhookSecret, Text(User(cook.OwnerTelegramId), "/start"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(await ChatAccessAsync(cook.BotId));
    }

    [Fact]
    public async Task AfterRelease_TheOldOwnersMiniAppLogin_IsACustomer()
    {
        var cook = await ReleasedCookAsync();

        using var client = fixture.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/auth/miniapp", new { botId = cook.BotId, initData = MiniAppLoginTests.SignedInitData(cook.BotToken, cook.OwnerTelegramId) }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var roles = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["roles"]!.AsArray().Select(role => role!.GetValue<string>());
        Assert.Equal([Roles.Customer], roles);
    }

    [Fact]
    public async Task TheOldOwnersOpenCookToken_Gets401CookOwnerChanged_AtItsNextRequest()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var token = Services.GetRequiredService<JwtIssuer>()
            .IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, [Roles.Cook]).Token;
        using var client = fixture.CreateClient(token);
        using var before = await client.GetAsync("/api/cook/settings", Ct);
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);

        using var release = await ReleaseAsync(cook.CookId);
        using var after = await client.GetAsync("/api/cook/settings", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        Assert.Equal("cook_owner_changed", await CodeAsync(after));
    }

    [Fact]
    public async Task TheOldOwnersCustomerViewToken_Gets401_AfterRelease()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var token = Services.GetRequiredService<JwtIssuer>()
            .IssueMiniAppPreview(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, DateTimeOffset.UtcNow.AddHours(1)).Token;
        using var client = fixture.CreateClient(token);
        using var before = await client.GetAsync("/api/customer/menus/today", Ct);
        Assert.NotEqual(HttpStatusCode.Unauthorized, before.StatusCode);

        using var release = await ReleaseAsync(cook.CookId);
        using var after = await client.GetAsync("/api/customer/menus/today", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        Assert.Equal("cook_owner_changed", await CodeAsync(after));
    }

    [Fact]
    public async Task AnAdminsImpersonationSession_KeepsWorking_AfterRelease()
    {
        var api = ImpersonationApi.For(fixture);
        var cook = await ApiSeed.SeedCookAsync(Services);
        var owner = await api.AdminAsync(AdminRole.Owner);
        var session = await api.SessionAsync(owner, cook.CookId, write: true);

        using var release = await ReleaseAsync(cook.CookId);
        var read = await api.GetAsync(session.Token, "/api/cook/settings");

        Assert.Equal(HttpStatusCode.OK, read.Status);
    }

    [Fact]
    public async Task AnotherCooksToken_IsNotAffected_ByARelease()
    {
        var released = await ApiSeed.SeedCookAsync(Services);
        var other = await ApiSeed.SeedCookAsync(Services);
        var token = Services.GetRequiredService<JwtIssuer>()
            .IssueMiniApp(other.OwnerUserId, other.OwnerTelegramId, other.CookId, other.BotId, [Roles.Cook]).Token;

        using var release = await ReleaseAsync(released.CookId);
        using var client = fixture.CreateClient(token);
        using var response = await client.GetAsync("/api/cook/settings", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AfterRelease_ABotlessCook_IsTakenWithTheCreateBotButton_AndNoNewTrial()
    {
        var ownerless = await OwnerlessCookAsync(fixture);
        var first = User(ApiSeed.NextTelegramId(), "Aziza");
        await AcceptAsync(first, await LinkAsync(fixture, ownerless.Id));
        var trialBefore = (await CookAsync(Services, ownerless.Id)).TrialEndsAt;
        Assert.NotNull(trialBefore);
        using (var release = await ReleaseAsync(ownerless.Id))
        {
            Assert.Equal(HttpStatusCode.OK, release.StatusCode);
        }

        var second = User(ApiSeed.NextTelegramId(), "Dilnoza");
        await AcceptAsync(second, await LinkAsync(fixture, ownerless.Id));

        Assert.Equal(trialBefore, (await CookAsync(Services, ownerless.Id)).TrialEndsAt);
        var done = (await Outbox.MessagesAsync(fixture.Factory, PlatformBotId(Services), second["id"]!.GetValue<long>()))[^1];
        Assert.StartsWith(Template("platform.handover_done_again").Split('{')[0], done.Field("text"), StringComparison.Ordinal);
        Assert.StartsWith("https://t.me/newbot/", done.Json("reply_markup")!["inline_keyboard"]![0]![0]!["url"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal([second["id"]!.GetValue<long>()], await WithDbAsync(Services, db => db.BotCreationRequests.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.CookId == ownerless.Id && row.UsedAt == null).Select(row => row.CreatorTelegramId).ToListAsync(Ct)));
        Assert.Equal(1, await WithDbAsync(Services, db => db.Events.IgnoreQueryFilters([TenantFilter.Name])
            .CountAsync(row => row.CookId == ownerless.Id && row.Type == EventType.CookRegistered, Ct)));
    }
}
