using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Owner;
using Preppa.Api.Tests.Seed;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Tests.Shared;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Owner;

/// <summary>
/// The platform bot's owner mode (step 8): the nightly report (21:00, once per date, 0-order cooks marked), the
/// owner commands for admins only (support with masked phones), and the webhook health alert (once per 30 minutes).
/// </summary>
[Collection(Preppa.Api.Tests.Billing.BillingCollection.Name)]
public sealed class OwnerBotTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private long PlatformBotId => TelegramUpdates.PlatformBotId(Services);

    private NightlyOwnerReportJob Report => Services.GetRequiredService<NightlyOwnerReportJob>();

    private static DateTimeOffset At(int hour, int minute) => TashkentTime.At(Today, new TimeOnly(hour, minute));

    // ---- Nightly report ----

    /// <summary>A personal address's name or text: never in owner-bot messages (SPEC "Manzillar va xarita"), only counted.</summary>
    private const string PersonalSentinel = "sentinel-personal-uy";

    [Fact]
    public async Task NightlyReport_At21_ZeroOrderCooksMarked_AddressesTrialsErrors()
    {
        var tag = "n" + Guid.NewGuid().ToString("N")[..6];
        var malika = await CookAsync(Services, $"Malika {tag}", CookStatus.Active);
        var shoira = await CookAsync(Services, $"Shoira {tag}", CookStatus.Active);
        var dilnoza = await CookAsync(Services, $"Dilnoza {tag}", CookStatus.Active);
        var nodira = await CookAsync(Services, $"Nodira {tag}", CookStatus.Trial, trialEndsAt: At(21, 5).AddDays(3));
        var gone = await CookAsync(Services, $"Ketgan {tag}", CookStatus.Churned);
        await MenuAsync(Services, malika.CookId, Today, MenuStatus.Closed,
            new SeedOrder("IT Park", 30_000), new SeedOrder("IT Park", 30_000), new SeedOrder("Bank", 30_000), new SeedOrder("Bank", 30_000, Cancelled: true),
            new SeedOrder(PersonalSentinel, 30_000, Personal: true), new SeedOrder(PersonalSentinel, 30_000, Personal: true));
        await MenuAsync(Services, shoira.CookId, Today, MenuStatus.Closed, new SeedOrder("Bank", 35_000));
        await MenuAsync(Services, dilnoza.CookId, Today.AddDays(-2), MenuStatus.Closed, new SeedOrder("Bank", 35_000));
        await MenuAsync(Services, nodira.CookId, Today, MenuStatus.Closed);
        await WithDbAsync(Services, async db =>
        {
            db.BotErrors.Add(new BotError { CookId = malika.CookId, BotId = malika.BotId, Method = "sendMessage", ErrorCode = 403 });
            db.TgGroups.Add(new TgGroup
            {
                CookId = shoira.CookId,
                CookBotId = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).Where(bot => bot.CookId == shoira.CookId).Select(bot => bot.Id).SingleAsync(Ct),
                ChatId = -200_000 - shoira.CookId,
                Title = "Bank guruhi",
                BotStatus = GroupBotStatus.Kicked,
                BotRemovedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            });
            await db.SaveChangesAsync(Ct);
        });
        long[] cooks = [malika.CookId, shoira.CookId, dilnoza.CookId, nodira.CookId, gone.CookId];


        // The owner exists only while the report runs: an owner gets every other test's owner alerts too.
        long ownerChat;
        await using (var owner = await TemporaryAdminAsync(AdminRole.Owner))
        {
            ownerChat = owner.TelegramId;
            long[] owners = [owner.TelegramId];
            Assert.False(await Report.RunOnceAsync(At(20, 59), cooks, owners, Ct));
            Assert.True(await Report.RunOnceAsync(At(21, 0), cooks, owners, Ct));
            Assert.False(await Report.RunOnceAsync(At(21, 1), cooks, owners, Ct));
        }

        var message = Assert.Single(
            (await Outbox.MessagesAsync(fixture.Factory, PlatformBotId, ownerChat)).Select(call => call.Field("text")!),
            text => text.StartsWith("Bugun, ", StringComparison.Ordinal));
        Assert.Equal(
            $"""
            Bugun, {Today:dd.MM.yyyy}
            Faol oshpazlar: 2/4 | Buyurtmalar: 6 | GMV: 185 000 so'm

            [OK]  Malika {tag}: 5 buyurtma (IT Park 2, Bank 1, shaxsiy 2)
            [OK]  Shoira {tag}: 1 buyurtma
            [!]   Dilnoza {tag}: 0 buyurtma, 2 ish kunidan beri menyu yo'q
            [!]   Nodira {tag}: 0 buyurtma

            Sinov tugayapti: Nodira {tag} (3 kun)

            Xatolar: 1 (bot guruhdan chiqarilgan: 1)
            """.ReplaceLineEndings("\n"),
            message);
    }

    [Fact]
    public async Task NightlyReport_TimeComesFromSettings()
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        Assert.Equal(new TimeOnly(21, 0), await NightlyOwnerReportJob.ReportTimeAsync(db, Ct));

        // Inside a transaction that is never committed: the shared database keeps its 21:00.
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        db.Settings.Add(new Setting { Key = NightlyOwnerReportJob.SettingKey, Value = "\"20:30\"" });
        await db.SaveChangesAsync(Ct);

        Assert.Equal(new TimeOnly(20, 30), await NightlyOwnerReportJob.ReportTimeAsync(db, Ct));
    }

    // ---- Owner commands ----

    [Fact]
    public async Task CookCommand_OwnerGetsCardWithPanelLink_SupportSeesMaskedPhoneAndCannotSearchIt()
    {
        await using var owner = await TemporaryAdminAsync(AdminRole.Owner);
        await using var support = await TemporaryAdminAsync(AdminRole.Support);
        var tag = "n" + Guid.NewGuid().ToString("N")[..6];
        var cook = await CookAsync(Services, $"Malika {tag}", CookStatus.Active, phone: "+998901234567", district: "Chilonzor");

        var ownerReply = await ReplyAsync(owner.TelegramId, $"/cook malika {tag}", $"Malika {tag} — ");
        var supportReply = await ReplyAsync(support.TelegramId, $"/cook Malika {tag}", $"Malika {tag} — ");
        var byPhone = await ReplyAsync(support.TelegramId, "/cook 901234567", "Topilmadi");

        Assert.StartsWith($"Malika {tag} — faol\nTelefon: +998901234567\nTuman: Chilonzor\n", ownerReply);
        Assert.EndsWith($"{ApiFactory.AdminPanelUrl}/cooks/{cook.CookId}", ownerReply);
        Assert.Contains("Telefon: +998 90 *** ** 67", supportReply);
        Assert.Equal("Topilmadi: 901234567", byPhone);
    }

    /// <summary>Q5: owner-bot commands about a cook with personal-address orders show no address name, text or point.</summary>
    [Fact]
    public async Task OwnerCommands_NeverShowPersonalAddresses()
    {
        await using var owner = await TemporaryAdminAsync(AdminRole.Owner);
        var tag = "n" + Guid.NewGuid().ToString("N")[..6];
        var cook = await CookAsync(Services, $"Malika {tag}", CookStatus.Active);
        await MenuAsync(Services, cook.CookId, Today, MenuStatus.Open, new SeedOrder("IT Park", 30_000), new SeedOrder(PersonalSentinel, 30_000, Personal: true));

        string[] replies =
        [
            await ReplyAsync(owner.TelegramId, $"/cook malika {tag}", $"Malika {tag} — "),
            await ReplyAsync(owner.TelegramId, "/stats", "Bugun"),
        ];

        Assert.All(replies, reply =>
        {
            Assert.DoesNotContain(PersonalSentinel, reply, StringComparison.Ordinal);
            Assert.DoesNotContain("41.2875", reply, StringComparison.Ordinal);
            Assert.DoesNotContain("69.2041", reply, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task CookCommand_SeveralMatches_ListedToChoose()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Support);
        var tag = "n" + Guid.NewGuid().ToString("N")[..6];
        await CookAsync(Services, $"Malika {tag}");
        await CookAsync(Services, $"Malika opa {tag}");

        var reply = await ReplyAsync(owner.TelegramId, $"/cook {tag}", "2 ta oshpaz topildi");

        Assert.StartsWith("2 ta oshpaz topildi, aniqroq yozing:\n• Malika ", reply);
    }

    [Fact]
    public async Task StatsErrorsTrials_ForAdmins()
    {
        await using var support = await TemporaryAdminAsync(AdminRole.Support);
        var tag = "n" + Guid.NewGuid().ToString("N")[..6];
        await CookAsync(Services, $"Nodira {tag}", CookStatus.Trial, trialEndsAt: DateTimeOffset.UtcNow.AddDays(3));

        var stats = await ReplyAsync(support.TelegramId, "/stats", "Bugun, ");
        var errors = await ReplyAsync(support.TelegramId, "/errors", "Oxirgi xatolar:", "Xato yo'q.");
        var trials = await ReplyAsync(support.TelegramId, "/trials", "Sinovdagi oshpazlar:");

        Assert.StartsWith($"Bugun, {Today:dd.MM.yyyy}: faol oshpazlar ", stats);
        Assert.Contains("\n7 kun: haftalik faol ", stats);
        Assert.Contains("MRR: ", stats);
        Assert.True(errors == "Xato yo'q." || (errors.StartsWith("Oxirgi xatolar:\n", StringComparison.Ordinal) && errors.Split('\n').Length <= 11));
        Assert.StartsWith("Sinovdagi oshpazlar:\n", trials);
        Assert.Contains($"Nodira {tag}: 3 kun qoldi", trials);
    }

    // /stats counts the same cooks as the panel and the nightly report: suspended and churned cooks are out of every
    // total, orders and GMV included (SPEC "Metrikalar ta'riflari": one formula everywhere).
    [Fact]
    public async Task Stats_CountOnlyWorkingCooks_LikeThePanelAndTheReport()
    {
        var busy = await CookAsync(Services, status: CookStatus.Active);
        var suspended = await CookAsync(Services, status: CookStatus.Suspended);
        var churned = await CookAsync(Services, status: CookStatus.Churned);
        await MenuAsync(Services, busy.CookId, Today, MenuStatus.Open, new SeedOrder("IT Park", 35_000));
        await MenuAsync(Services, suspended.CookId, Today, MenuStatus.Open, new SeedOrder("Bank", 50_000), new SeedOrder("Bank", 50_000));
        await MenuAsync(Services, churned.CookId, Today, MenuStatus.Open, new SeedOrder("Bank", 20_000));
        await RefreshAsync(Services);

        var stats = await Services.GetRequiredService<OwnerBot>().StatsAsync(
            new AdminRecipient(1, Language.Uz, AdminRole.Owner), [busy.CookId, suspended.CookId, churned.CookId], Ct);

        Assert.StartsWith($"Bugun, {Today:dd.MM.yyyy}: faol oshpazlar 1/1, buyurtmalar 1, GMV 35 000 so'm\n7 kun: ", stats);
        Assert.Contains(", buyurtmalar 1, GMV 35 000 so'm\nSinovda: 0", stats);
    }

    [Fact]
    public async Task OwnerCommands_FromSomeoneElse_NoPlatformData()
    {
        var stranger = ApiSeed.NextTelegramId();

        foreach (var command in new[] { "/stats", "/cook Malika", "/errors", "/trials" })
        {
            await PostCommandAsync(stranger, command);
        }

        var texts = (await Outbox.MessagesAsync(fixture.Factory, PlatformBotId, stranger)).Select(call => call.Field("text")!).ToList();
        Assert.DoesNotContain(texts, text => text.Contains("oshpaz", StringComparison.OrdinalIgnoreCase) || text.Contains("xato", StringComparison.OrdinalIgnoreCase));
    }

    // ---- Webhook health ----

    [Fact]
    public async Task WebhookHealth_PendingUpdatesAlertOwners_AtMostOncePer30Minutes()
    {
        await using var owner = await TemporaryAdminAsync(AdminRole.Owner);
        var cook = await CookAsync(Services, $"Malika {Guid.NewGuid():N}"[..14]);
        fixture.Factory.Telegram.On(cook.BotId, "getWebhookInfo", call => WebhookInfo(call, pending: 60));
        var job = Services.GetRequiredService<WebhookHealthCheckJob>();

        Assert.Equal([cook.BotId], await job.RunOnceAsync([cook.BotId], [owner.TelegramId], Ct));
        Assert.Empty(await job.RunOnceAsync([cook.BotId], [owner.TelegramId], Ct));

        var alert = Assert.Single(
            (await Outbox.MessagesAsync(fixture.Factory, PlatformBotId, owner.TelegramId)).Select(call => call.Field("text")!),
            text => text.Contains($"@cook_{cook.BotId}_bot", StringComparison.Ordinal));
        Assert.Contains("webhook'ida muammo: 60 ta kutayotgan update", alert);

        // 30 minutes after the alert the key is free again (checked on the throttle: no second broadcast to every owner).
        var key = $"webhook:{cook.BotId}";
        var sentAt = await WithDbAsync(Services, db => db.AlertThrottles.Where(row => row.Key == key).Select(row => row.SentAt).SingleAsync(Ct));
        Assert.False(await TakeAsync(key, sentAt.AddMinutes(29)));
        Assert.True(await TakeAsync(key, sentAt.AddMinutes(30)));
        Assert.False(await TakeAsync(key, sentAt.AddMinutes(31)));
    }

    private async Task<bool> TakeAsync(string key, DateTimeOffset now)
    {
        await using var scope = Services.CreateAsyncScope();
        return await AlertThrottles.TryTakeAsync(
            scope.ServiceProvider.GetRequiredService<PreppaDbContext>(), key, now, WebhookHealthCheckJob.AlertInterval, Ct);
    }

    [Fact]
    public async Task WebhookHealth_RecentErrorAlerts_HealthyOrOldErrorDoesNot()
    {
        var failing = await CookAsync(Services);
        var healthy = await CookAsync(Services);
        var oldError = await CookAsync(Services);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        fixture.Factory.Telegram.On(failing.BotId, "getWebhookInfo", call => WebhookInfo(call, pending: 3, errorAt: now - 60, error: "Wrong response from the webhook: 502 Bad Gateway"));
        fixture.Factory.Telegram.On(healthy.BotId, "getWebhookInfo", call => WebhookInfo(call, pending: 0));
        fixture.Factory.Telegram.On(oldError.BotId, "getWebhookInfo", call => WebhookInfo(call, pending: 1, errorAt: now - 3600, error: "Connection timed out"));

        // No owner to tell in this test: the alert is decided (and throttled) all the same.
        var alerted = await Services.GetRequiredService<WebhookHealthCheckJob>().RunOnceAsync([failing.BotId, healthy.BotId, oldError.BotId], [], Ct);

        Assert.Equal([failing.BotId], alerted);
    }

    // A platform bot that cannot be reached (its getMe fails) must not stop the check of the cook bots.
    [Fact]
    public async Task WebhookHealth_PlatformBotFailure_StillChecksCookBots()
    {
        // A host of its own: the shared host's platform bot already knows its username and never asks getMe again.
        await using var factory = new ApiFactory(fixture.ConnectionString);
        var cook = await CookAsync(Services);
        factory.Telegram.On(PlatformBotId, "getMe", _ => FakeTelegramResponse.Error(401, "Unauthorized"));
        factory.Telegram.On(cook.BotId, "getWebhookInfo", call => WebhookInfo(call, pending: 60));

        var alerted = await factory.Services.GetRequiredService<WebhookHealthCheckJob>().RunOnceAsync([cook.BotId], [], Ct);

        Assert.Equal([cook.BotId], alerted);
    }

    /// <summary>
    /// An admin with a Telegram id, removed from <c>admin_users</c> when the test ends: every owner gets every owner
    /// alert, so an owner left behind would add to every later test's broadcast.
    /// </summary>
    private async Task<TemporaryAdmin> TemporaryAdminAsync(AdminRole role) =>
        new(Services, await ApiSeed.SeedAdminAsync(Services, role));

    private sealed class TemporaryAdmin(IServiceProvider services, SeededAdmin admin) : IAsyncDisposable
    {
        public long TelegramId => admin.TelegramId;

        public ValueTask DisposeAsync() => new(WithDbAsync(services, db =>
            db.AdminUsers.Where(row => row.UserId == admin.UserId).ExecuteDeleteAsync(CancellationToken.None)));
    }

    private static FakeTelegramResponse WebhookInfo(TelegramCall call, int pending, long? errorAt = null, string? error = null)
    {
        var info = new JsonObject { ["url"] = $"{ApiFactory.WebhookBaseUrl}/tg/{call.BotId}", ["has_custom_certificate"] = false, ["pending_update_count"] = pending };
        if (errorAt is { } at)
        {
            info["last_error_date"] = at;
            info["last_error_message"] = error;
        }

        return FakeTelegramResponse.Ok(info);
    }

    /// <summary>
    /// The command's reply: the one new message that starts with one of <paramref name="starts"/>. An owner also gets
    /// every owner alert other tests cause meanwhile, so the reply is picked out, not taken as "the last message".
    /// </summary>
    private async Task<string> ReplyAsync(long telegramId, string text, params string[] starts)
    {
        var before = (await Outbox.MessagesAsync(fixture.Factory, PlatformBotId, telegramId)).Count;
        await PostCommandAsync(telegramId, text);
        var messages = await Outbox.MessagesAsync(fixture.Factory, PlatformBotId, telegramId);
        return Assert.Single(
            messages.Skip(before).Select(call => call.Field("text")!),
            reply => starts.Any(start => reply.StartsWith(start, StringComparison.Ordinal)));
    }

    private async Task PostCommandAsync(long telegramId, string text)
    {
        using var client = fixture.CreateClient();
        using var response = await TelegramUpdates.PostAsync(
            client, PlatformBotId, TelegramUpdates.PlatformSecret(Services), TelegramUpdates.Text(TelegramUpdates.User(telegramId), text), Ct);
        response.EnsureSuccessStatusCode();
    }
}
