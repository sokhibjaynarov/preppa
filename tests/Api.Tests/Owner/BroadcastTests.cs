using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Admin;
using Preppa.Api.Auth;
using Preppa.Api.Tests.Billing;
using Preppa.Api.Tests.Seed;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Tests.Shared;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Owner;

/// <summary>
/// Step 14, Task 11: the owner's broadcast to cooks. A broadcast goes out only after a test to the owner's own chat
/// with the exact text, once (compare-and-set), one outbox message per cook. The shared database holds other tests'
/// cooks, so each test limits the recipients to its own cooks through <see cref="BroadcastRecipientScope"/> (the
/// way the jobs take <c>onlyCookIds</c>); the class is in the billing collection, so no other test sends one meanwhile.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class BroadcastTests(ApiPostgresFixture fixture) : IAsyncLifetime
{
    private readonly List<SeededAdmin> _admins = [];

    private IServiceProvider Services => fixture.Services;

    private long PlatformBotId => TelegramUpdates.PlatformBotId(Services);

    private BroadcastRecipientScope Scope => Services.GetRequiredService<BroadcastRecipientScope>();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        Scope.OnlyCookIds = null;

        // An owner with a Telegram id would get every later test's owner alerts; broadcasts keep a SET NULL reference to the admin, so delete them with it.
        foreach (var admin in _admins)
        {
            await WithDbAsync(Services, async db =>
            {
                await db.Broadcasts.Where(row => row.CreatedBy == db.AdminUsers.Where(a => a.UserId == admin.UserId).Select(a => a.Id).First())
                    .ExecuteDeleteAsync(CancellationToken.None);
                await db.AdminUsers.Where(row => row.UserId == admin.UserId).ExecuteDeleteAsync(CancellationToken.None);
            });
        }
    }

    private async Task<(HttpClient Client, SeededAdmin Admin)> OwnerAsync(bool withTelegram = true)
    {
        var admin = withTelegram ? await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner) : await SilentAdminAsync(Services, AdminRole.Owner);
        if (withTelegram)
        {
            _admins.Add(admin);
        }

        return (fixture.CreateClient(AdminToken(Services, admin, AdminRole.Owner)), admin);
    }

    private async Task<SeededCook> CookAsync(CookStatus status = CookStatus.Active) =>
        await BillingSeed.CookAsync(Services, status);

    private async Task<long> CreateAsync(HttpClient client, string text = "Salom, oshpazlar", string audience = "all")
    {
        using var response = await client.PostAsJsonAsync("/api/admin/broadcasts", new { text, audience }, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!.GetValue<long>();
    }

    private static async Task<JsonObject> ItemAsync(HttpClient client, long id)
    {
        var list = (await client.GetFromJsonAsync<JsonArray>("/api/admin/broadcasts", Ct))!;
        return list.Select(item => item!.AsObject()).Single(item => item["id"]!.GetValue<long>() == id);
    }

    [Fact]
    public async Task Create_ReturnsRecipientCount_PerAudience()
    {
        var active = await CookAsync(CookStatus.Active);
        var trial = await CookAsync(CookStatus.Trial);
        var pastDue = await CookAsync(CookStatus.PastDue);
        var suspended = await CookAsync(CookStatus.Suspended);
        var churned = await CookAsync(CookStatus.Churned);
        var debtor = await CookAsync(CookStatus.Active);
        await BillingSeed.InvoiceAsync(Services, debtor.CookId, new DateOnly(2026, 9, 1), DateTimeOffset.UtcNow.AddDays(-3));
        var notYetDue = await CookAsync(CookStatus.Active);
        await BillingSeed.InvoiceAsync(Services, notYetDue.CookId, new DateOnly(2026, 9, 1), DateTimeOffset.UtcNow.AddDays(3));
        var paid = await CookAsync(CookStatus.Active);
        await BillingSeed.InvoiceAsync(Services, paid.CookId, new DateOnly(2026, 9, 1), DateTimeOffset.UtcNow.AddDays(-30), status: InvoiceStatus.Paid);
        var noTelegram = await CookAsync(CookStatus.Active);
        await WithDbAsync(Services, db => db.Users.IgnoreQueryFilters().Where(user => user.Id == noTelegram.OwnerUserId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(user => user.TelegramUserId, (long?)null)
                .SetProperty(user => user.Phone, ApiSeed.NextPhone()), Ct));
        Scope.OnlyCookIds = [active.CookId, trial.CookId, pastDue.CookId, suspended.CookId, churned.CookId, debtor.CookId, notYetDue.CookId, paid.CookId, noTelegram.CookId];
        var (client, _) = await OwnerAsync();

        async Task<int> CountAsync(string audience)
        {
            using var response = await client.PostAsJsonAsync("/api/admin/broadcasts", new { text = "Matn", audience }, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["recipientCount"]!.GetValue<int>();
        }

        // noTelegram has no chat with the platform bot: never counted.
        Assert.Equal(6, await CountAsync("all"));
        Assert.Equal(4, await CountAsync("active"));
        Assert.Equal(1, await CountAsync("trial"));
        Assert.Equal(1, await CountAsync("debtor"));
    }

    [Fact]
    public async Task CreateAndEdit_WithoutTheirAuditRow_ChangeNothing()
    {
        Scope.OnlyCookIds = [(await CookAsync()).CookId];
        var (client, admin) = await OwnerAsync();
        var id = await CreateAsync(client, "Birinchi matn");
        var edit = new { text = "Ikkinchi matn " + Guid.NewGuid().ToString("N")[..8], audience = "trial" };
        var before = await ItemAsync(client, id);

        await using (await RefusedInserts.IntoAsync(
            Services, "audit_log", $"NEW.action IN ('broadcast.create', 'broadcast.update') AND NEW.actor_user_id = {admin.UserId}"))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => CreateAsync(client, edit.text));
            await Assert.ThrowsAnyAsync<Exception>(async () =>
                (await client.PutAsJsonAsync($"/api/admin/broadcasts/{id}", edit, Ct)).EnsureSuccessStatusCode());
        }

        Assert.False(await WithDbAsync(Services, db => db.Broadcasts.AnyAsync(row => row.Text == edit.text, Ct)));
        Assert.Equal(before.ToJsonString(), (await ItemAsync(client, id)).ToJsonString());

        using var again = await client.PutAsJsonAsync($"/api/admin/broadcasts/{id}", edit, Ct);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(edit.text, (await ItemAsync(client, id))["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task Create_ValidatesTextAndAudience()
    {
        var (client, _) = await OwnerAsync();

        foreach (var body in new object[]
        {
            new { text = "   ", audience = "all" },
            new { text = new string('a', 4097), audience = "all" },
            new { text = "Matn", audience = "everyone" },
            new { text = "Matn", audience = (string?)null },
            new { text = (string?)null, audience = "all" },
        })
        {
            using var response = await client.PostAsJsonAsync("/api/admin/broadcasts", body, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var edge = await client.PostAsJsonAsync("/api/admin/broadcasts", new { text = new string('a', 4096), audience = "all" }, Ct);
        Assert.Equal(HttpStatusCode.OK, edge.StatusCode);
    }

    [Fact]
    public async Task Test_RequiresOwnerTelegram()
    {
        var (client, _) = await OwnerAsync(withTelegram: false);
        var id = await CreateAsync(client);

        using var response = await client.PostAsync($"/api/admin/broadcasts/{id}/test", null, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False((await ItemAsync(client, id))["tested"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Test_SendsTextToOwnChat_AndMarksTested()
    {
        var (client, admin) = await OwnerAsync();
        var id = await CreateAsync(client, "Sinov matni");

        using var response = await client.PostAsync($"/api/admin/broadcasts/{id}/test", null, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var messages = await Outbox.MessagesAsync(fixture.Factory, PlatformBotId, admin.TelegramId);
        Assert.Equal("Sinov matni", Assert.Single(messages, call => call.Field("text") == "Sinov matni").Field("text"));
        Assert.True((await ItemAsync(client, id))["tested"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Send_WithoutTest_409()
    {
        var cook = await CookAsync();
        Scope.OnlyCookIds = [cook.CookId];
        var (client, _) = await OwnerAsync();
        var id = await CreateAsync(client);

        using var response = await client.PostAsync($"/api/admin/broadcasts/{id}/send", null, Ct);

        await AssertNotTestedAsync(response);
        Assert.Equal("draft", (await ItemAsync(client, id))["status"]!.GetValue<string>());
        Assert.Empty(await Messages(cook));
    }

    [Fact]
    public async Task Send_AfterTextChanged_409()
    {
        var cook = await CookAsync();
        Scope.OnlyCookIds = [cook.CookId];
        var (client, _) = await OwnerAsync();
        var id = await CreateAsync(client, "Birinchi matn");
        (await client.PostAsync($"/api/admin/broadcasts/{id}/test", null, Ct)).EnsureSuccessStatusCode();

        using var update = await client.PutAsJsonAsync($"/api/admin/broadcasts/{id}", new { text = "Boshqa matn", audience = "all" }, Ct);
        update.EnsureSuccessStatusCode();
        using var refused = await client.PostAsync($"/api/admin/broadcasts/{id}/send", null, Ct);

        await AssertNotTestedAsync(refused);
        Assert.False((await ItemAsync(client, id))["tested"]!.GetValue<bool>());

        (await client.PostAsync($"/api/admin/broadcasts/{id}/test", null, Ct)).EnsureSuccessStatusCode();
        using var sent = await client.PostAsync($"/api/admin/broadcasts/{id}/send", null, Ct);
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        Assert.Equal("Boshqa matn", Assert.Single(await Messages(cook)).Field("text"));
    }

    [Fact]
    public async Task Send_AfterAudienceChanged_409()
    {
        var cook = await CookAsync(CookStatus.Trial);
        Scope.OnlyCookIds = [cook.CookId];
        var (client, _) = await OwnerAsync();
        var id = await CreateAsync(client, "Auditoriya matni", "trial");
        (await client.PostAsync($"/api/admin/broadcasts/{id}/test", null, Ct)).EnsureSuccessStatusCode();

        using var update = await client.PutAsJsonAsync($"/api/admin/broadcasts/{id}", new { text = "Auditoriya matni", audience = "all" }, Ct);
        update.EnsureSuccessStatusCode();
        Assert.False((await ItemAsync(client, id))["tested"]!.GetValue<bool>());
        using var refused = await client.PostAsync($"/api/admin/broadcasts/{id}/send", null, Ct);

        await AssertNotTestedAsync(refused);
        Assert.Empty(await Messages(cook));
    }

    [Fact]
    public async Task Send_Twice_OneMessagePerCook()
    {
        var first = await CookAsync();
        var second = await CookAsync(CookStatus.Trial);
        Scope.OnlyCookIds = [first.CookId, second.CookId];
        var (client, _) = await OwnerAsync();
        var id = await CreateAsync(client, "Ikki marta emas");
        (await client.PostAsync($"/api/admin/broadcasts/{id}/test", null, Ct)).EnsureSuccessStatusCode();

        var responses = await Task.WhenAll(
            client.PostAsync($"/api/admin/broadcasts/{id}/send", null, Ct),
            client.PostAsync($"/api/admin/broadcasts/{id}/send", null, Ct));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        var rows = await WithRowsAsync(id);
        Assert.Equal(new[] { first.OwnerTelegramId, second.OwnerTelegramId }.Order(), rows.Select(row => row.ChatId).Order());
        Assert.Equal("Ikki marta emas", Assert.Single(await Messages(first)).Field("text"));
        Assert.Equal("Ikki marta emas", Assert.Single(await Messages(second)).Field("text"));
        using var third = await client.PostAsync($"/api/admin/broadcasts/{id}/send", null, Ct);
        Assert.Equal(HttpStatusCode.Conflict, third.StatusCode);
        Assert.DoesNotContain("broadcast_not_tested", await third.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    /// <summary>The panel says "test it first", not "already sent": nobody got anything.</summary>
    private static async Task AssertNotTestedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("broadcast_not_tested", (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["title"]!.GetValue<string>());
    }

    [Fact]
    public async Task Results_CountSentAndFailed()
    {
        var delivered = await CookAsync();
        var blocked = await CookAsync();
        Scope.OnlyCookIds = [delivered.CookId, blocked.CookId];
        var (client, _) = await OwnerAsync();
        var id = await CreateAsync(client, "Natija matni");
        (await client.PostAsync($"/api/admin/broadcasts/{id}/test", null, Ct)).EnsureSuccessStatusCode();
        fixture.Factory.Telegram.Enqueue(
            PlatformBotId,
            "sendMessage",
            call => call.Field("chat_id") == blocked.OwnerTelegramId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            FakeTelegramResponse.Error(403, "Forbidden: bot was blocked by the user"));

        (await client.PostAsync($"/api/admin/broadcasts/{id}/send", null, Ct)).EnsureSuccessStatusCode();
        await Outbox.DrainedAsync(Services, delivered.OwnerTelegramId);
        await Outbox.DrainedAsync(Services, blocked.OwnerTelegramId);

        for (var read = 0; read < 2; read++)
        {
            var item = await ItemAsync(client, id);
            Assert.Equal(2, item["recipientCount"]!.GetValue<int>());
            Assert.Equal(1, item["sent"]!.GetValue<int>());
            Assert.Equal(1, item["failed"]!.GetValue<int>());
            Assert.Equal(0, item["pending"]!.GetValue<int>());
            Assert.Equal("sent", item["status"]!.GetValue<string>());
        }

        await WithDbAsync(Services, async db =>
        {
            var row = await db.Broadcasts.AsNoTracking().SingleAsync(broadcast => broadcast.Id == id, Ct);
            Assert.Equal((1, 1), (row.SentCount, row.FailedCount));
        });
    }

    /// <summary>The panel's last question before a send names the draft's number in the list, so it is counted when the list is read.</summary>
    [Fact]
    public async Task List_CountsADraftsRecipientsNow_AndKeepsTheNumberOfASentOne()
    {
        var first = await CookAsync();
        Scope.OnlyCookIds = [first.CookId];
        var (client, _) = await OwnerAsync();
        var draft = await CreateAsync(client, "Qoralama");
        var sent = await CreateAsync(client, "Yuborilgan");
        (await client.PostAsync($"/api/admin/broadcasts/{sent}/test", null, Ct)).EnsureSuccessStatusCode();
        (await client.PostAsync($"/api/admin/broadcasts/{sent}/send", null, Ct)).EnsureSuccessStatusCode();

        var second = await CookAsync();
        Scope.OnlyCookIds = [first.CookId, second.CookId];

        Assert.Equal(2, (await ItemAsync(client, draft))["recipientCount"]!.GetValue<int>());
        Assert.Equal(1, (await ItemAsync(client, sent))["recipientCount"]!.GetValue<int>());
    }

    [Fact]
    public async Task Update_OnlyDraft_And_Unknown404()
    {
        var cook = await CookAsync();
        Scope.OnlyCookIds = [cook.CookId];
        var (client, _) = await OwnerAsync();
        var id = await CreateAsync(client);
        (await client.PostAsync($"/api/admin/broadcasts/{id}/test", null, Ct)).EnsureSuccessStatusCode();
        (await client.PostAsync($"/api/admin/broadcasts/{id}/send", null, Ct)).EnsureSuccessStatusCode();

        using var late = await client.PutAsJsonAsync($"/api/admin/broadcasts/{id}", new { text = "Kech", audience = "all" }, Ct);
        using var unknownPut = await client.PutAsJsonAsync("/api/admin/broadcasts/999999999", new { text = "x", audience = "all" }, Ct);
        using var unknownTest = await client.PostAsync("/api/admin/broadcasts/999999999/test", null, Ct);
        using var unknownSend = await client.PostAsync("/api/admin/broadcasts/999999999/send", null, Ct);

        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownPut.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownTest.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownSend.StatusCode);
    }

    [Fact]
    public async Task Writes_AreAudited()
    {
        var cook = await CookAsync();
        Scope.OnlyCookIds = [cook.CookId];
        var (client, admin) = await OwnerAsync();
        var id = await CreateAsync(client, "Audit matni");
        (await client.PutAsJsonAsync($"/api/admin/broadcasts/{id}", new { text = "Audit matni 2", audience = "trial" }, Ct)).EnsureSuccessStatusCode();
        (await client.PostAsync($"/api/admin/broadcasts/{id}/test", null, Ct)).EnsureSuccessStatusCode();
        (await client.PostAsync($"/api/admin/broadcasts/{id}/send", null, Ct)).EnsureSuccessStatusCode();

        await WithDbAsync(Services, async db =>
        {
            var actions = await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
                .Where(entry => entry.Entity == "broadcast" && entry.EntityId == id.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .OrderBy(entry => entry.Id).ToListAsync(Ct);
            Assert.Equal(["broadcast.create", "broadcast.update", "broadcast.send"], actions.Select(entry => entry.Action));
            Assert.All(actions, entry => Assert.Equal(admin.UserId, entry.ActorUserId));
            Assert.Null(actions[0].Before);
            Assert.Contains("Audit matni", actions[1].Before!, StringComparison.Ordinal);
            Assert.Contains("sending", actions[2].After!, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Support_403()
    {
        using var support = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));
        var body = new { text = "Matn", audience = "all" };

        var responses = new[]
        {
            await support.GetAsync("/api/admin/broadcasts", Ct),
            await support.PostAsJsonAsync("/api/admin/broadcasts", body, Ct),
            await support.PutAsJsonAsync("/api/admin/broadcasts/1", body, Ct),
            await support.PostAsync("/api/admin/broadcasts/1/test", null, Ct),
            await support.PostAsync("/api/admin/broadcasts/1/send", null, Ct),
        };

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
    }

    [Fact]
    public void EveryBroadcastRoute_RequiresTheOwnerPolicy()
    {
        var routes = Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/admin/broadcasts", StringComparison.Ordinal) == true)
            .ToList();

        Assert.Equal(5, routes.Count);
        Assert.All(routes, route => Assert.Contains(Policies.Owner, route.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy)));
    }

    private async Task<IReadOnlyList<TelegramCall>> Messages(SeededCook cook) =>
        await Outbox.MessagesAsync(fixture.Factory, PlatformBotId, cook.OwnerTelegramId);

    private async Task<List<Preppa.Domain.Platform.OutboxMessage>> WithRowsAsync(long broadcastId)
    {
        var rows = new List<Preppa.Domain.Platform.OutboxMessage>();
        await WithDbAsync(Services, async db => rows.AddRange(await db.OutboxMessages.AsNoTracking()
            .Where(row => row.AlertKey == "broadcast:" + broadcastId).ToListAsync(Ct)));
        return rows;
    }
}
