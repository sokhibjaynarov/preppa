using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Api.Tests.Telegram;
using Oshpazim.Tests.Shared;
using static Oshpazim.Api.Tests.Owner.StatsSeed;
using static Oshpazim.Api.Tests.Telegram.TelegramUpdates;

namespace Oshpazim.Api.Tests.Admin;

/// <summary>
/// Step 15, Task 4: the owner lists open invites and revokes one. The revoke is one conditional DELETE against the
/// acceptance's conditional UPDATE, so a revoked token is simply unknown to the bot and a race has one winner. Invites
/// are created by a silent support admin (no Telegram id): no owner alert for the cooks these tests register.
/// </summary>
[Collection(Oshpazim.Api.Tests.Billing.BillingCollection.Name)]
public sealed class InviteRevokeTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private async Task<(long Id, string Token)> SeedAsync(InviteType type, TimeSpan lifetime, bool used = false, long? creatorUserId = null)
    {
        var creator = creatorUserId ?? (await SilentAdminAsync(Services, AdminRole.Support)).UserId;
        var token = Guid.NewGuid().ToString("N")[..22];
        var now = DateTimeOffset.UtcNow;
        var id = await WithDbAsync(Services, async db =>
        {
            var invite = new Invite
            {
                Type = type,
                Token = token,
                CreatedBy = creator,
                ExpiresAt = now + lifetime,
                CreatedAt = now,
                UsedBy = used ? creator : null,
                UsedAt = used ? now : null,
            };
            db.Invites.Add(invite);
            await db.SaveChangesAsync(Ct);
            return invite.Id;
        });
        return (id, token);
    }

    private async Task<HttpClient> OwnerAsync() => fixture.CreateClient(AdminToken(Services, await SilentAdminAsync(Services, AdminRole.Owner), AdminRole.Owner));

    private async Task DeliverAsync(JsonObject update)
    {
        using var client = fixture.CreateClient();
        using var response = await PostAsync(client, PlatformBotId(Services), PlatformSecret(Services), update, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private Task<IReadOnlyList<TelegramCall>> MessagesAsync(long telegramId) => Outbox.MessagesAsync(fixture.Factory, PlatformBotId(Services), telegramId);

    private async Task<bool> InviteExistsAsync(long id) => await WithDbAsync(Services, async db => await db.Invites.AnyAsync(invite => invite.Id == id, Ct));

    private async Task<bool> HasCookAsync(long telegramId) => await WithDbAsync(Services, async db => await (
            from cook in db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            join owner in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on cook.OwnerUserId equals owner.Id
            where owner.TelegramUserId == telegramId
            select cook.Id).AnyAsync(Ct));

    private async Task<bool> HasAdminAsync(long telegramId) => await WithDbAsync(Services, async db => await (
            from admin in db.AdminUsers
            join person in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on admin.UserId equals person.Id
            where person.TelegramUserId == telegramId
            select admin.Id).AnyAsync(Ct));

    /// <summary>The reply is picked by its text (<c>platform.invite_invalid</c>, uz), never as "the last message".</summary>
    private static void AssertInvalidReply(IReadOnlyList<TelegramCall> messages)
    {
        Assert.True(DefaultTemplates.TryGet("platform.invite_invalid", Language.Uz, out var invalid));
        Assert.Contains(messages, message => message.Field("text") == invalid);
    }

    [Fact]
    public async Task List_ShowsOnlyUnusedAndUnexpired_NewestFirst_NeverTokenOrLink()
    {
        using var owner = await OwnerAsync();
        var creator = await SilentAdminAsync(Services, AdminRole.Support);
        await WithDbAsync(Services, async db => await db.Users.IgnoreQueryFilters([TenantFilter.Name]).Where(user => user.Id == creator.UserId)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.FirstName, "Sardor"), Ct));
        var older = await SeedAsync(InviteType.Cook, TimeSpan.FromDays(3), creatorUserId: creator.UserId);
        var newer = await SeedAsync(InviteType.Admin, TimeSpan.FromDays(5), creatorUserId: creator.UserId);
        var used = await SeedAsync(InviteType.Cook, TimeSpan.FromDays(3), used: true);
        var expired = await SeedAsync(InviteType.Cook, TimeSpan.FromDays(-1));
        await WithDbAsync(Services, async db => await db.Invites.Where(invite => invite.Id == newer.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(invite => invite.CreatedAt, DateTimeOffset.UtcNow.AddMinutes(1)), Ct));

        using var response = await owner.GetAsync("/api/admin/invites", Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        var items = JsonNode.Parse(body)!["items"]!.AsArray().Select(item => item!.AsObject()).ToList();
        var ids = items.Select(item => item["id"]!.GetValue<long>()).ToList();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(older.Id, ids);
        Assert.Contains(newer.Id, ids);
        Assert.DoesNotContain(used.Id, ids);
        Assert.DoesNotContain(expired.Id, ids);
        Assert.True(ids.IndexOf(newer.Id) < ids.IndexOf(older.Id));
        var row = items.Single(item => item["id"]!.GetValue<long>() == newer.Id);
        Assert.Equal("Sardor", row["createdByName"]!.GetValue<string>());
        Assert.Equal("admin", row["type"]!.GetValue<string>().ToLowerInvariant());
        Assert.NotNull(row["createdAt"]);
        Assert.NotNull(row["expiresAt"]);
        foreach (var token in new[] { older.Token, newer.Token })
        {
            Assert.DoesNotContain(token, body, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("t.me", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RevokedCookInvite_AtStart_IsInvalid_AndNoCookIsCreated()
    {
        using var owner = await OwnerAsync();
        var invite = await SeedAsync(InviteType.Cook, TimeSpan.FromDays(1));
        var telegramId = ApiSeed.NextTelegramId();

        using var revoke = await owner.DeleteAsync($"/api/admin/invites/{invite.Id}", Ct);
        await DeliverAsync(Text(User(telegramId), "/start c_" + invite.Token));

        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        AssertInvalidReply(await MessagesAsync(telegramId));
        Assert.False(await HasCookAsync(telegramId));
        Assert.False(await InviteExistsAsync(invite.Id));
    }

    [Fact]
    public async Task RevokedAdminInvite_AtStart_IsInvalid_AndNoAdminIsCreated()
    {
        using var owner = await OwnerAsync();
        var invite = await SeedAsync(InviteType.Admin, TimeSpan.FromDays(1));
        var telegramId = ApiSeed.NextTelegramId();

        using var revoke = await owner.DeleteAsync($"/api/admin/invites/{invite.Id}", Ct);
        await DeliverAsync(Text(User(telegramId), "/start i_" + invite.Token));

        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        AssertInvalidReply(await MessagesAsync(telegramId));
        Assert.False(await HasAdminAsync(telegramId));
    }

    [Fact]
    public async Task CookInviteRevokedMidRegistration_IsNotLinkedAtTheEnd()
    {
        using var owner = await OwnerAsync();
        var invite = await SeedAsync(InviteType.Cook, TimeSpan.FromDays(1));
        var user = User(ApiSeed.NextTelegramId());
        var telegramId = user["id"]!.GetValue<long>();
        await DeliverAsync(Text(user, "/start c_" + invite.Token));
        await DeliverAsync(Text(user, "Madina"));
        await DeliverAsync(Contact(user, telegramId, ApiSeed.NextPhone().TrimStart('+')));
        await DeliverAsync(Text(user, "Chilonzor"));

        using var revoke = await owner.DeleteAsync($"/api/admin/invites/{invite.Id}", Ct);
        await DeliverAsync(Photo(user));

        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        AssertInvalidReply(await MessagesAsync(telegramId));
        Assert.False(await HasCookAsync(telegramId));
        Assert.False(await InviteExistsAsync(invite.Id));
    }

    [Fact]
    public async Task UsedOrUnknownInvite_Gets404_AndStaysUsed()
    {
        using var owner = await OwnerAsync();
        var used = await SeedAsync(InviteType.Cook, TimeSpan.FromDays(1), used: true);

        using var usedResponse = await owner.DeleteAsync($"/api/admin/invites/{used.Id}", Ct);
        using var unknown = await owner.DeleteAsync("/api/admin/invites/999999999", Ct);

        Assert.Equal(HttpStatusCode.NotFound, usedResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.True(await InviteExistsAsync(used.Id));
        Assert.Equal(0, await WithDbAsync(Services, async db => await db.AuditLog.CountAsync(entry => entry.Action == "invite_revoked" && entry.EntityId == used.Id.ToString(), Ct)));
    }

    [Fact]
    public async Task RevokeRacingAnAdminAcceptance_HasOneWinner()
    {
        using var owner = await OwnerAsync();
        for (var round = 0; round < 6; round++)
        {
            var invite = await SeedAsync(InviteType.Admin, TimeSpan.FromDays(1));
            var telegramId = ApiSeed.NextTelegramId();
            var start = new TaskCompletionSource();

            var accept = Task.Run(async () =>
            {
                await start.Task;
                await DeliverAsync(Text(User(telegramId), "/start i_" + invite.Token));
            }, Ct);
            var revoke = Task.Run(async () =>
            {
                await start.Task;
                return await owner.DeleteAsync($"/api/admin/invites/{invite.Id}", Ct);
            }, Ct);
            start.SetResult();
            await accept;
            using var response = await revoke;

            var admin = await HasAdminAsync(telegramId);
            var deleted = !await InviteExistsAsync(invite.Id);
            Assert.True(admin ^ deleted, $"round {round}: admin={admin}, deleted={deleted}");
            Assert.Equal(deleted ? HttpStatusCode.NoContent : HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task RevokeRacingACookAcceptance_HasOneWinner()
    {
        using var owner = await OwnerAsync();
        for (var round = 0; round < 4; round++)
        {
            var invite = await SeedAsync(InviteType.Cook, TimeSpan.FromDays(1));
            var user = User(ApiSeed.NextTelegramId());
            var telegramId = user["id"]!.GetValue<long>();
            await DeliverAsync(Text(user, "/start c_" + invite.Token));
            await DeliverAsync(Text(user, "Malika"));
            await DeliverAsync(Contact(user, telegramId, ApiSeed.NextPhone().TrimStart('+')));
            await DeliverAsync(Text(user, "Chilonzor"));
            var start = new TaskCompletionSource();

            var accept = Task.Run(async () =>
            {
                await start.Task;
                await DeliverAsync(Photo(user));
            }, Ct);
            var revoke = Task.Run(async () =>
            {
                await start.Task;
                return await owner.DeleteAsync($"/api/admin/invites/{invite.Id}", Ct);
            }, Ct);
            start.SetResult();
            await accept;
            using var response = await revoke;

            var cook = await HasCookAsync(telegramId);
            var deleted = !await InviteExistsAsync(invite.Id);
            Assert.True(cook ^ deleted, $"round {round}: cook={cook}, deleted={deleted}");
            Assert.Equal(deleted ? HttpStatusCode.NoContent : HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task Revoke_WritesAnAuditRow_WithoutTheToken()
    {
        var admin = await SilentAdminAsync(Services, AdminRole.Owner);
        using var owner = fixture.CreateClient(AdminToken(Services, admin, AdminRole.Owner));
        var invite = await SeedAsync(InviteType.Cook, TimeSpan.FromDays(2));

        using var response = await owner.DeleteAsync($"/api/admin/invites/{invite.Id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var entry = await WithDbAsync(Services, async db => await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .SingleAsync(row => row.Action == "invite_revoked" && row.EntityId == invite.Id.ToString(), Ct));
        Assert.Equal(AuditActorType.Owner, entry.ActorType);
        Assert.Equal(admin.UserId, entry.ActorUserId);
        Assert.Equal("invites", entry.Entity);
        var before = JsonNode.Parse(entry.Before!)!;
        Assert.Equal("cook", before["type"]!.GetValue<string>());
        Assert.NotNull(before["expires_at"]);
        Assert.DoesNotContain(invite.Token, entry.Before!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Support_GetsListAndRevoke403()
    {
        var invite = await SeedAsync(InviteType.Cook, TimeSpan.FromDays(1));
        using var support = fixture.CreateClient(AdminToken(Services, await SilentAdminAsync(Services, AdminRole.Support), AdminRole.Support));

        using var list = await support.GetAsync("/api/admin/invites", Ct);
        using var revoke = await support.DeleteAsync($"/api/admin/invites/{invite.Id}", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, revoke.StatusCode);
        Assert.True(await InviteExistsAsync(invite.Id));
    }
}
