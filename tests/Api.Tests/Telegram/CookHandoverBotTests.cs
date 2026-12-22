using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Auth;
using Preppa.Api.Tests.Admin;
using Preppa.Api.Tests.Auth;
using Preppa.Api.Tests.Owner;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Tests.Shared;
using static Preppa.Api.Tests.Admin.HandoverSeed;
using static Preppa.Api.Tests.Owner.StatsSeed;
using static Preppa.Api.Tests.Telegram.TelegramUpdates;

namespace Preppa.Api.Tests.Telegram;

/// <summary>
/// Cook handover PR2 (docs/superpowers/specs/2026-12-10-cook-handover.md §2 "Oshpaz", §4 "Topshirish", §13a): the
/// person the owner sent the <c>h_</c> link to presses Start, sends their own phone contact and becomes the cook's
/// owner in one transaction; then only they get "Botimni yaratish". Trial days come from the settings, so the class
/// shares <see cref="Billing.BillingCollection"/>.
/// </summary>
[Collection(Billing.BillingCollection.Name)]
public sealed class CookHandoverBotTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private FakeTelegramApi Api => fixture.Factory.Telegram;

    private static string Template(string key)
    {
        Assert.True(DefaultTemplates.TryGet(key, Language.Uz, out var text), key);
        return text;
    }

    /// <summary>The fixed start of a template, up to its first placeholder.</summary>
    private static string Prefix(string key) => Template(key).Split('{')[0];

    private async Task DeliverAsync(JsonObject update)
    {
        using var client = fixture.CreateClient();
        using var response = await PostAsync(client, PlatformBotId(Services), PlatformSecret(Services), update, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private Task<IReadOnlyList<TelegramCall>> MessagesAsync(long telegramId) =>
        Outbox.MessagesAsync(fixture.Factory, PlatformBotId(Services), telegramId);

    private static JsonObject Person(string firstName = "Dilnoza", string? username = null)
    {
        var user = User(ApiSeed.NextTelegramId(), firstName, "Karimova");
        if (username is not null)
        {
            user["username"] = username;
        }

        return user;
    }

    private static long Id(JsonObject user) => user["id"]!.GetValue<long>();

    private static JsonObject OwnContact(JsonObject user, string phone) => Contact(user, Id(user), phone.TrimStart('+'));

    private async Task<(long CookId, string Name, HandoverLink Link)> OpenLinkAsync(string? expectedPhone = null)
    {
        var cook = await OwnerlessCookAsync(fixture);
        return (cook.Id, cook.Name, await LinkAsync(fixture, cook.Id, expectedPhone));
    }

    private async Task AcceptAsync(JsonObject user, HandoverLink link, string phone)
    {
        await DeliverAsync(Text(user, "/start h_" + link.Token));
        await DeliverAsync(OwnContact(user, phone));
    }

    private Task<List<long>> RequestCreatorsAsync(long cookId) =>
        WithDbAsync(Services, db => db.BotCreationRequests.IgnoreQueryFilters([TenantFilter.Name])
            .Where(request => request.CookId == cookId).Select(request => request.CreatorTelegramId).ToListAsync(Ct));

    private Task<RegistrationDraft?> DraftAsync(long telegramId) =>
        WithDbAsync(Services, db => (
                from draft in db.RegistrationDrafts
                join user in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on draft.UserId equals user.Id
                where user.TelegramUserId == telegramId
                select draft)
            .AsNoTracking().SingleOrDefaultAsync(Ct));

    [Fact]
    public async Task HandoverStart_OpenInvite_SendsWelcomeWithTheCooksName_AndRequestContactKeyboard()
    {
        var (_, name, link) = await OpenLinkAsync();
        var user = Person();

        await DeliverAsync(Text(user, "/start h_" + link.Token));

        var welcome = Assert.Single(await MessagesAsync(Id(user)));
        Assert.StartsWith(Prefix("platform.handover_welcome"), welcome.Field("text"), StringComparison.Ordinal);
        Assert.Contains(name, welcome.Field("text"), StringComparison.Ordinal);
        var button = welcome.Json("reply_markup")!["keyboard"]![0]![0]!;
        Assert.True(button["request_contact"]!.GetValue<bool>());
        Assert.Equal(Template("platform.phone_button"), button["text"]!.GetValue<string>());
        Assert.Equal(RegistrationStep.HandoverPhone, (await DraftAsync(Id(user)))!.Step);
        Assert.Null((await InviteAsync(Services, link.InviteId))!.UsedAt);
    }

    [Fact]
    public async Task HandoverStep_TextInsteadOfContact_AsksForThePhoneAgain_DraftAndInviteStay()
    {
        var (_, _, link) = await OpenLinkAsync();
        var user = Person();
        await DeliverAsync(Text(user, "/start h_" + link.Token));

        await DeliverAsync(Text(user, "+998901234567"));

        var messages = await MessagesAsync(Id(user));
        Assert.Equal(2, messages.Count);
        Assert.Equal(Template("platform.phone_invalid"), messages[1].Field("text"));
        Assert.True(messages[1].Json("reply_markup")!["keyboard"]![0]![0]!["request_contact"]!.GetValue<bool>());
        Assert.Equal(RegistrationStep.HandoverPhone, (await DraftAsync(Id(user)))!.Step);
        Assert.Null((await InviteAsync(Services, link.InviteId))!.UsedAt);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("used")]
    [InlineData("revoked")]
    [InlineData("unknown")]
    [InlineData("cook invite")]
    public async Task HandoverStart_ExpiredUsedRevokedOrUnknown_RepliesInvalid(string kind)
    {
        var (_, _, link) = await OpenLinkAsync();
        var token = link.Token;
        switch (kind)
        {
            case "expired":
                await ExpireAsync(Services, link.InviteId);
                break;
            case "used":
                await AcceptAsync(Person(), link, Phone());
                break;
            case "revoked":
                using (var owner = fixture.CreateClient(await OwnerTokenAsync(Services)))
                {
                    Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"/api/admin/invites/{link.InviteId}", Ct)).StatusCode);
                }

                break;
            case "unknown":
                token = "AAAAAAAAAAAAAAAAAAAAAA";
                break;
            default:
                var creator = await SilentAdminAsync(Services, AdminRole.Support);
                token = Guid.NewGuid().ToString("N")[..22];
                await WithDbAsync(Services, async db =>
                {
                    db.Invites.Add(new Invite { Type = InviteType.Cook, Token = token, CreatedBy = creator.UserId, ExpiresAt = DateTimeOffset.UtcNow.AddDays(1) });
                    await db.SaveChangesAsync(Ct);
                });
                break;
        }

        var user = Person();
        await DeliverAsync(Text(user, "/start h_" + token));

        Assert.Equal(Template("platform.handover_invalid"), Assert.Single(await MessagesAsync(Id(user))).Field("text"));
        Assert.Null(await DraftAsync(Id(user)));
    }

    [Fact]
    public async Task HandoverContact_OwnContact_MakesUserOwner_SetsPhone_StartsTrialFromSettings_UsesInvite_AuditsAndLogsEvent()
    {
        var (cookId, name, link) = await OpenLinkAsync();
        var user = Person();
        var phone = Phone();
        var before = DateTimeOffset.UtcNow;
        var trialDays = await WithDbAsync(Services, db => Api_TrialDaysAsync(db));

        await AcceptAsync(user, link, phone);

        var userId = await UserIdAsync(Services, Id(user));
        var cook = await CookAsync(Services, cookId);
        Assert.Equal(userId, cook.OwnerUserId);
        Assert.Equal(phone, cook.Phone);
        Assert.Equal(CookStatus.Trial, cook.Status);
        Assert.InRange(cook.TrialEndsAt!.Value, before.AddDays(trialDays).AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(trialDays).AddMinutes(1));
        Assert.Equal("admin", cook.Source);

        var invite = (await InviteAsync(Services, link.InviteId))!;
        Assert.Equal(userId, invite.UsedBy);
        Assert.NotNull(invite.UsedAt);

        var accepted = Assert.Single(await AuditAsync(Services, cookId, "cook.handover_accepted"));
        Assert.Equal(AuditActorType.Cook, accepted.ActorType);
        Assert.Equal(userId, accepted.ActorUserId);
        Assert.Equal(link.InviteId, JsonNode.Parse(accepted.After!)!["invite_id"]!.GetValue<long>());
        Assert.DoesNotContain(link.Token, accepted.After, StringComparison.Ordinal);
        Assert.Equal(1, await WithDbAsync(Services, db => db.Events.IgnoreQueryFilters([TenantFilter.Name])
            .CountAsync(e => e.CookId == cookId && e.Type == EventType.CookRegistered, Ct)));
        Assert.Null(await DraftAsync(Id(user)));

        var done = (await MessagesAsync(Id(user)))[^1];
        Assert.StartsWith("Tabriklaymiz, Dilnoza!", done.Field("text"), StringComparison.Ordinal);
        Assert.Contains(name, done.Field("text"), StringComparison.Ordinal);
        Assert.Contains($"sinov davri {trialDays} kun", done.Field("text"), StringComparison.Ordinal);
        var button = done.Json("reply_markup")!["inline_keyboard"]![0]![0]!;
        Assert.Equal(Template("platform.create_bot_button"), button["text"]!.GetValue<string>());
        Assert.StartsWith($"https://t.me/newbot/{PlatformBotTests.PlatformUsername}/", button["url"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    /// <summary>The trial length is the owner's setting (§13a.10): changed here, it shows in the message and the date.</summary>
    [Fact]
    public async Task HandoverContact_TrialLength_FollowsTheSetting_NotAFixedFourteen()
    {
        var saved = await WithDbAsync(Services, db => db.Settings.AsNoTracking()
            .Where(setting => setting.Key == Preppa.Api.Admin.PlatformSettings.TrialDaysKey).Select(setting => setting.Value).SingleOrDefaultAsync(Ct));
        await WithDbAsync(Services, async db => await Preppa.Api.Billing.BillingSettings.SetAsync(db, Preppa.Api.Admin.PlatformSettings.TrialDaysKey, "9", Ct));
        try
        {
            var (cookId, _, link) = await OpenLinkAsync();
            var user = Person();
            var before = DateTimeOffset.UtcNow;

            await AcceptAsync(user, link, Phone());

            Assert.InRange((await CookAsync(Services, cookId)).TrialEndsAt!.Value, before.AddDays(9).AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(9).AddMinutes(1));
            Assert.Contains("sinov davri 9 kun", (await MessagesAsync(Id(user)))[^1].Field("text"), StringComparison.Ordinal);
        }
        finally
        {
            await WithDbAsync(Services, async db =>
            {
                if (saved is null)
                {
                    await db.Settings.Where(setting => setting.Key == Preppa.Api.Admin.PlatformSettings.TrialDaysKey).ExecuteDeleteAsync(CancellationToken.None);
                }
                else
                {
                    await Preppa.Api.Billing.BillingSettings.SetAsync(db, Preppa.Api.Admin.PlatformSettings.TrialDaysKey, saved, CancellationToken.None);
                }
            });
        }
    }

    /// <summary>
    /// "30 kun faolliksiz" counts from the latest sign of life. A cook the owner made more than 30 days ago has none of its
    /// own yet: taking it over is one, or the next morning's check would close the account a day old.
    /// </summary>
    [Fact]
    public async Task HandoverAccept_CookMadeLongAgo_IsActivity_NotChurnedTheNextMorning()
    {
        var (cookId, _, link) = await OpenLinkAsync();
        await WithDbAsync(Services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(cook => cook.Id == cookId)
            .ExecuteUpdateAsync(set => set.SetProperty(cook => cook.CreatedAt, DateTimeOffset.UtcNow.AddDays(-40)), Ct));
        var before = DateTimeOffset.UtcNow;

        await AcceptAsync(Person(), link, Phone());

        await Services.GetRequiredService<Preppa.Api.Billing.TrialAndDueChecks>().RunOnceAsync(DateTimeOffset.UtcNow.AddDays(1), [cookId], Ct);
        var cook = await CookAsync(Services, cookId);
        Assert.Equal(CookStatus.Trial, cook.Status);
        Assert.InRange(cook.LastActiveAt!.Value, before.AddSeconds(-1), DateTimeOffset.UtcNow.AddSeconds(1));
    }

    [Theory]
    [InlineData("another person's contact")]
    [InlineData("forwarded")]
    [InlineData("typed by hand")]
    public async Task HandoverContact_ForeignOrForwardedContact_IsRejected_InviteStaysOpen(string kind)
    {
        var (cookId, _, link) = await OpenLinkAsync();
        var user = Person();
        await DeliverAsync(Text(user, "/start h_" + link.Token));

        await DeliverAsync(kind switch
        {
            "another person's contact" => Contact(user, ApiSeed.NextTelegramId(), "998901112233"),
            "forwarded" => Contact(user, Id(user), "998901112233", forwarded: true),
            _ => Contact(user, contactUserId: null, "998901112233"),
        });

        Assert.Equal(Template("platform.phone_invalid"), (await MessagesAsync(Id(user)))[^1].Field("text"));
        Assert.Null((await CookAsync(Services, cookId)).OwnerUserId);
        Assert.Null((await InviteAsync(Services, link.InviteId))!.UsedAt);
        Assert.Equal(RegistrationStep.HandoverPhone, (await DraftAsync(Id(user)))!.Step);

        // The person's own contact still works afterwards.
        await DeliverAsync(OwnContact(user, Phone()));
        Assert.NotNull((await CookAsync(Services, cookId)).OwnerUserId);
    }

    [Fact]
    public async Task HandoverContact_ExpectedPhoneSet_Mismatch_IsRejected_InviteStaysOpen_MatchingPhoneWins()
    {
        var expected = Phone();
        var (cookId, _, link) = await OpenLinkAsync(expected);
        var stranger = Person("Begona");

        await AcceptAsync(stranger, link, Phone());

        Assert.Equal(Template("platform.handover_phone_mismatch"), (await MessagesAsync(Id(stranger)))[^1].Field("text"));
        Assert.Null((await CookAsync(Services, cookId)).OwnerUserId);
        Assert.Null((await InviteAsync(Services, link.InviteId))!.UsedAt);

        var cookPerson = Person();
        await AcceptAsync(cookPerson, link, expected);
        Assert.Equal(await UserIdAsync(Services, Id(cookPerson)), (await CookAsync(Services, cookId)).OwnerUserId);
    }

    [Fact]
    public async Task HandoverContact_AfterAccept_CreateBotRequestIsForTheCookOnly_OwnersGetTheNoticeWithoutIt()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var (cookId, name, link) = await OpenLinkAsync();
        var user = Person(username: "dilnoza_k");

        await AcceptAsync(user, link, Phone());

        Assert.Equal([Id(user)], await RequestCreatorsAsync(cookId));
        var notice = (await MessagesAsync(owner.TelegramId)).Single(message => message.Field("text")!.Contains(name, StringComparison.Ordinal));
        Assert.StartsWith(Prefix("owner.cook_handover_accepted"), notice.Field("text"), StringComparison.Ordinal);
        Assert.Contains("Dilnoza Karimova (@dilnoza_k)", notice.Field("text"), StringComparison.Ordinal);
        var button = notice.Json("reply_markup")!["inline_keyboard"]![0]![0]!;
        Assert.Equal($"{ApiFactory.AdminPanelUrl}/cooks/{cookId}", button["url"]!.GetValue<string>());
        Assert.DoesNotContain("newbot", notice.Json("reply_markup")!.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task HandoverContact_UserAlreadyOwnsCook_IsRejected_InviteNotConsumed_AuditedOnly()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var existing = await ApiSeed.SeedCookAsync(Services);
        var (cookId, name, link) = await OpenLinkAsync();
        var user = User(existing.OwnerTelegramId);

        await DeliverAsync(Text(user, "/start h_" + link.Token));

        Assert.Equal(Template("platform.handover_has_cook"), (await MessagesAsync(existing.OwnerTelegramId))[^1].Field("text"));
        Assert.Null((await CookAsync(Services, cookId)).OwnerUserId);
        Assert.Null((await InviteAsync(Services, link.InviteId))!.UsedAt);
        var rejected = Assert.Single(await AuditAsync(Services, cookId, "cook.handover_rejected"));
        Assert.Equal("has_cook", rejected.Reason);
        Assert.DoesNotContain(await MessagesAsync(owner.TelegramId), message => message.Field("text")!.Contains(name, StringComparison.Ordinal));

        // Tapping the link again repeats the reply, not the audit row.
        await DeliverAsync(Text(user, "/start h_" + link.Token));
        Assert.Equal(2, (await MessagesAsync(existing.OwnerTelegramId)).Count(message => message.Field("text") == Template("platform.handover_has_cook")));
        Assert.Single(await AuditAsync(Services, cookId, "cook.handover_rejected"));
    }

    [Fact]
    public async Task HandoverContact_UserGotACookBetweenStartAndContact_IsRejected_InviteNotConsumed()
    {
        var (cookId, _, link) = await OpenLinkAsync();
        var user = Person();
        await DeliverAsync(Text(user, "/start h_" + link.Token));
        var other = await StatsSeed.CookAsync(Services);
        var userId = await UserIdAsync(Services, Id(user));
        await WithDbAsync(Services, db => db.Database.ExecuteSqlAsync($"UPDATE cooks SET owner_user_id = {userId} WHERE id = {other.CookId}", Ct));

        await DeliverAsync(OwnContact(user, Phone()));

        Assert.Equal(Template("platform.handover_has_cook"), (await MessagesAsync(Id(user)))[^1].Field("text"));
        Assert.Null((await CookAsync(Services, cookId)).OwnerUserId);
        Assert.Null((await InviteAsync(Services, link.InviteId))!.UsedAt);
    }

    [Fact]
    public async Task HandoverStart_UserWithRegistrationDraft_DropsTheDraftForTheHandover()
    {
        var (cookId, _, link) = await OpenLinkAsync();
        var user = Person();
        await DeliverAsync(Callback(user, "reg:"));
        await DeliverAsync(Text(user, "Boshqa nom"));
        Assert.Equal(RegistrationStep.Phone, (await DraftAsync(Id(user)))!.Step);

        await AcceptAsync(user, link, Phone());

        Assert.Null(await DraftAsync(Id(user)));
        var cook = await CookAsync(Services, cookId);
        Assert.Equal(await UserIdAsync(Services, Id(user)), cook.OwnerUserId);
        Assert.NotEqual("Boshqa nom", cook.DisplayName);
    }

    [Fact]
    public async Task HandoverContact_InviteExpiredBetweenStartAndContact_IsRejected()
    {
        var (cookId, _, link) = await OpenLinkAsync();
        var user = Person();
        await DeliverAsync(Text(user, "/start h_" + link.Token));
        await ExpireAsync(Services, link.InviteId);

        await DeliverAsync(OwnContact(user, Phone()));

        Assert.Equal(Template("platform.handover_invalid"), (await MessagesAsync(Id(user)))[^1].Field("text"));
        Assert.Null((await CookAsync(Services, cookId)).OwnerUserId);
        Assert.Null(await DraftAsync(Id(user)));
    }

    [Fact]
    public async Task HandoverAccept_CookGotOwnerMeanwhile_UpdatesNothing()
    {
        var (cookId, _, link) = await OpenLinkAsync();
        var user = Person();
        await DeliverAsync(Text(user, "/start h_" + link.Token));
        var someone = await ApiSeed.SeedCookAsync(Services);
        await WithDbAsync(Services, db => db.Database.ExecuteSqlAsync($"UPDATE cooks SET owner_user_id = {someone.OwnerUserId} WHERE id = {cookId}", Ct));

        await DeliverAsync(OwnContact(user, Phone()));

        Assert.Equal(Template("platform.handover_invalid"), (await MessagesAsync(Id(user)))[^1].Field("text"));
        Assert.Equal(someone.OwnerUserId, (await CookAsync(Services, cookId)).OwnerUserId);
        Assert.Null((await InviteAsync(Services, link.InviteId))!.UsedAt);
    }

    [Fact]
    public async Task HandoverAccept_TwoUsersRacing_HasOneWinner()
    {
        for (var round = 0; round < 4; round++)
        {
            var (cookId, _, link) = await OpenLinkAsync();
            var first = Person("Aziza");
            var second = Person("Barno");
            await DeliverAsync(Text(first, "/start h_" + link.Token));
            await DeliverAsync(Text(second, "/start h_" + link.Token));
            var start = new TaskCompletionSource();

            var tasks = new[] { first, second }.Select(user => Task.Run(async () =>
            {
                await start.Task;
                await DeliverAsync(OwnContact(user, Phone()));
            }, Ct)).ToArray();
            start.SetResult();
            await Task.WhenAll(tasks);

            var owner = (await CookAsync(Services, cookId)).OwnerUserId;
            var winners = new[] { await UserIdAsync(Services, Id(first)), await UserIdAsync(Services, Id(second)) }.Count(id => id == owner);
            Assert.True(winners == 1, $"round {round}: owner {owner}");
            Assert.Single(await AuditAsync(Services, cookId, "cook.handover_accepted"));
            Assert.Equal((await InviteAsync(Services, link.InviteId))!.UsedBy, owner);
        }
    }

    [Fact]
    public async Task HandoverAccept_RevokeRacing_HasOneWinner()
    {
        using var ownerClient = fixture.CreateClient(await OwnerTokenAsync(Services));
        for (var round = 0; round < 4; round++)
        {
            var (cookId, _, link) = await OpenLinkAsync();
            var user = Person();
            await DeliverAsync(Text(user, "/start h_" + link.Token));
            var start = new TaskCompletionSource();

            var accept = Task.Run(async () =>
            {
                await start.Task;
                await DeliverAsync(OwnContact(user, Phone()));
            }, Ct);
            var revoke = Task.Run(async () =>
            {
                await start.Task;
                return await ownerClient.DeleteAsync($"/api/admin/invites/{link.InviteId}", Ct);
            }, Ct);
            start.SetResult();
            await accept;
            using var response = await revoke;

            var owned = (await CookAsync(Services, cookId)).OwnerUserId is not null;
            var deleted = await InviteAsync(Services, link.InviteId) is null;
            Assert.True(owned ^ deleted, $"round {round}: owned={owned}, deleted={deleted}");
            Assert.Equal(deleted ? HttpStatusCode.NoContent : HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task AfterHandover_CookCreatesBot_ManagedBotUpdateLinksItToTheCook()
    {
        var (cookId, _, link) = await OpenLinkAsync();
        var user = Person();
        await AcceptAsync(user, link, Phone());
        var botId = ManagedBotTests.NextBotId();
        Api.SetManagedBotToken(botId, ManagedBotTests.NewToken(botId));

        await ManagedBotTests.DeliverToPlatformAsync(fixture.Factory, ManagedBot(Id(user), botId, "dilnoza_food_bot"));

        Assert.Equal(cookId, (await ManagedBotTests.WaitForBotAsync(Services, botId, _ => true)).CookId);
    }

    [Fact]
    public async Task AfterHandover_AnOwnerCreatingTheBot_IsNotLinked()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var (_, _, link) = await OpenLinkAsync();
        await AcceptAsync(Person(), link, Phone());
        var botId = ManagedBotTests.NextBotId();

        await ManagedBotTests.DeliverToPlatformAsync(fixture.Factory, ManagedBot(owner.TelegramId, botId, "owner_made_bot"));

        Assert.Null(await ManagedBotTests.FindBotAsync(Services, botId));
    }

    [Fact]
    public async Task AfterHandover_MiniAppLoginThroughTheCooksBot_GivesTheCookRole()
    {
        var seeded = await ApiSeed.SeedCookAsync(Services);
        await OwnerlessSeed.MakeOwnerlessAsync(Services, seeded.CookId);
        var link = await LinkAsync(fixture, seeded.CookId);
        var user = Person();

        await AcceptAsync(user, link, Phone());

        using var client = fixture.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/auth/miniapp", new { botId = seeded.BotId, initData = MiniAppLoginTests.SignedInitData(seeded.BotToken, Id(user)) }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var roles = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["roles"]!.AsArray().Select(role => role!.GetValue<string>());
        Assert.Contains(Roles.Cook, roles);
    }

    [Fact]
    public async Task OrdinaryRegistration_NoLongerGivesOwnersACreateBotRequest()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId(), "Shoira"), "src_olx");

        Assert.Equal([cook.OwnerTelegramId], await RequestCreatorsAsync(cook.CookId));
        var alert = (await MessagesAsync(owner.TelegramId)).Single(message => message.Field("text")!.Contains("Shoira", StringComparison.Ordinal));
        Assert.DoesNotContain("newbot", alert.Json("reply_markup")?.ToJsonString() ?? "", StringComparison.Ordinal);
    }

    private static Task<int> Api_TrialDaysAsync(Infrastructure.Persistence.PreppaDbContext db) =>
        Preppa.Api.Admin.PlatformSettings.TrialDaysAsync(db, Ct);
}
