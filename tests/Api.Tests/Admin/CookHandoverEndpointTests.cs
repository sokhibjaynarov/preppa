using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using static Oshpazim.Api.Tests.Admin.HandoverSeed;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Admin;

/// <summary>
/// Cook handover PR2 (docs/superpowers/specs/2026-12-10-cook-handover.md §4 "Topshirish", §6): the owner makes a
/// one-time <c>h_</c> link for an ownerless cook. The token is in the creating response only; a new link replaces the
/// open one; revoking goes through the invites endpoint.
/// </summary>
public sealed class CookHandoverEndpointTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private async Task<JsonObject> GetStateAsync(long cookId, string? token = null)
    {
        using var client = fixture.CreateClient(token ?? await OwnerTokenAsync(Services));
        using var response = await client.GetAsync($"/api/admin/cooks/{cookId}/handover", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!.AsObject();
    }

    [Fact]
    public async Task CreateHandover_ReturnsHPrefixedPlatformLink_ForSevenDays_AndStoresInviteWithCookId()
    {
        var cook = await OwnerlessCookAsync(fixture);
        var before = DateTimeOffset.UtcNow;

        var link = await LinkAsync(fixture, cook.Id);

        Assert.Matches("^[A-Za-z0-9_-]{22}$", link.Token);
        Assert.InRange(link.ExpiresAt, before.AddDays(7).AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(7).AddMinutes(1));
        var invite = (await InviteAsync(Services, link.InviteId))!;
        Assert.Equal(InviteType.CookHandover, invite.Type);
        Assert.Equal(cook.Id, invite.CookId);
        Assert.Equal(link.Token, invite.Token);
        Assert.Null(invite.ExpectedPhone);
        Assert.Null(invite.UsedAt);
    }

    [Fact]
    public async Task CreateHandover_WithExpectedPhone_StoresItNormalized()
    {
        var cook = await OwnerlessCookAsync(fixture);

        var link = await LinkAsync(fixture, cook.Id, "90 123 45 67");

        Assert.Equal("+998901234567", (await InviteAsync(Services, link.InviteId))!.ExpectedPhone);
    }

    [Theory]
    [InlineData("12")]
    [InlineData("telefon")]
    public async Task CreateHandover_WithAnInvalidPhone_Gets400_AndNoLink(string phone)
    {
        var cook = await OwnerlessCookAsync(fixture);

        using var response = await PostLinkAsync(fixture, await OwnerTokenAsync(Services), cook.Id, phone);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("none", (await GetStateAsync(cook.Id))["state"]!.GetValue<string>());
    }

    [Fact]
    public async Task CreateHandover_TokenNeverInListGetOrAudit()
    {
        var cook = await OwnerlessCookAsync(fixture);
        var owner = await OwnerTokenAsync(Services);
        var link = await LinkAsync(fixture, cook.Id, ownerToken: owner);

        using var client = fixture.CreateClient(owner);
        var bodies = new List<string>();
        foreach (var url in new[] { $"/api/admin/cooks/{cook.Id}/handover", "/api/admin/invites", $"/api/admin/cooks/{cook.Id}", $"/api/admin/audit?cookId={cook.Id}" })
        {
            using var response = await client.GetAsync(url, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            bodies.Add(await response.Content.ReadAsStringAsync(Ct));
        }

        var audit = await WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters().Where(entry => entry.CookId == cook.Id).ToListAsync(Ct));
        bodies.AddRange(audit.Select(entry => $"{entry.Before} {entry.After} {entry.Reason} {entry.EntityId}"));
        Assert.All(bodies, body => Assert.DoesNotContain(link.Token, body, StringComparison.Ordinal));
        Assert.All(bodies, body => Assert.DoesNotContain("start=h_", body, StringComparison.Ordinal));

        var created = Assert.Single(await AuditAsync(Services, cook.Id, "cook.handover_created"));
        Assert.Equal(AuditActorType.Owner, created.ActorType);
        Assert.Equal(link.InviteId, JsonNode.Parse(created.After!)!["invite_id"]!.GetValue<long>());
        Assert.NotNull(JsonNode.Parse(created.After!)!["expires_at"]);
    }

    [Fact]
    public async Task CreateHandover_ForCookWithOwner_Gets409_CookHasOwner()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);

        using var response = await PostLinkAsync(fixture, await OwnerTokenAsync(Services), cook.CookId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("cook_has_owner", JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["code"]!.GetValue<string>());
        Assert.False(await WithDbAsync(Services, db => db.Invites.AnyAsync(invite => invite.CookId == cook.CookId, Ct)));
    }

    [Fact]
    public async Task CreateHandover_ForAnUnknownCook_Gets404()
    {
        using var response = await PostLinkAsync(fixture, await OwnerTokenAsync(Services), long.MaxValue);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateHandover_AsSupport_Gets403_ButSupportReadsTheState()
    {
        var cook = await OwnerlessCookAsync(fixture);
        var support = AdminToken(Services, await SilentAdminAsync(Services, AdminRole.Support), AdminRole.Support);

        using var response = await PostLinkAsync(fixture, support, cook.Id);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("none", (await GetStateAsync(cook.Id, support))["state"]!.GetValue<string>());
    }

    [Fact]
    public async Task CreateHandover_Again_ReplacesOpenInvite_OldTokenIsGone_AndAuditsReplaced()
    {
        var cook = await OwnerlessCookAsync(fixture);
        var first = await LinkAsync(fixture, cook.Id);

        var second = await LinkAsync(fixture, cook.Id);

        Assert.Null(await InviteAsync(Services, first.InviteId));
        Assert.NotNull(await InviteAsync(Services, second.InviteId));
        Assert.NotEqual(first.Token, second.Token);
        var revoked = Assert.Single(await AuditAsync(Services, cook.Id, "cook.handover_revoked"));
        Assert.Equal("replaced", revoked.Reason);
        Assert.Equal(first.InviteId, JsonNode.Parse(revoked.Before!)!["invite_id"]!.GetValue<long>());
        Assert.Equal(2, (await AuditAsync(Services, cook.Id, "cook.handover_created")).Count);
    }

    [Fact]
    public async Task CreateHandover_AfterAnExpiredOne_ReplacesIt()
    {
        var cook = await OwnerlessCookAsync(fixture);
        var expired = await LinkAsync(fixture, cook.Id);
        await ExpireAsync(Services, expired.InviteId);

        var fresh = await LinkAsync(fixture, cook.Id);

        Assert.Null(await InviteAsync(Services, expired.InviteId));
        Assert.Equal("open", (await GetStateAsync(cook.Id))["state"]!.GetValue<string>());
        Assert.Equal(fresh.InviteId, (await GetStateAsync(cook.Id))["inviteId"]!.GetValue<long>());
    }

    [Fact]
    public async Task CreateHandover_TwoAtOnce_LeaveOneOpenLink()
    {
        var cook = await OwnerlessCookAsync(fixture);
        var owner = await OwnerTokenAsync(Services);

        var responses = await Task.WhenAll(PostLinkAsync(fixture, owner, cook.Id), PostLinkAsync(fixture, owner, cook.Id));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(1, await WithDbAsync(Services, db => db.Invites.CountAsync(invite => invite.CookId == cook.Id && invite.UsedAt == null, Ct)));
    }

    [Fact]
    public async Task CreateHandover_RacingARevokeOfTheOldLink_NeverFails_AndLeavesAtMostOneOpenLink()
    {
        for (var round = 0; round < 5; round++)
        {
            var cook = await OwnerlessCookAsync(fixture);
            var old = await LinkAsync(fixture, cook.Id);
            var owner = await OwnerTokenAsync(Services);
            using var revoker = fixture.CreateClient(owner);

            var create = PostLinkAsync(fixture, owner, cook.Id);
            var revoke = revoker.DeleteAsync($"/api/admin/invites/{old.InviteId}", Ct);
            await Task.WhenAll(create, revoke);

            Assert.Equal(HttpStatusCode.OK, (await create).StatusCode);
            Assert.Contains((await revoke).StatusCode, new[] { HttpStatusCode.NoContent, HttpStatusCode.NotFound });
            Assert.Equal(1, await WithDbAsync(Services, db => db.Invites.CountAsync(invite => invite.CookId == cook.Id && invite.UsedAt == null, Ct)));
            Assert.Single(await AuditAsync(Services, cook.Id, "cook.handover_revoked"));
        }
    }

    [Fact]
    public async Task RevokeHandover_DeletesInvite_AuditsWithCookId()
    {
        var cook = await OwnerlessCookAsync(fixture);
        var link = await LinkAsync(fixture, cook.Id);
        using var client = fixture.CreateClient(await OwnerTokenAsync(Services));

        using var response = await client.DeleteAsync($"/api/admin/invites/{link.InviteId}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Null(await InviteAsync(Services, link.InviteId));
        var revoked = Assert.Single(await AuditAsync(Services, cook.Id, "cook.handover_revoked"));
        Assert.Equal("revoked", revoked.Reason);
        Assert.DoesNotContain(link.Token, revoked.Before, StringComparison.Ordinal);
        Assert.Equal("none", (await GetStateAsync(cook.Id))["state"]!.GetValue<string>());
    }

    [Fact]
    public async Task GetHandover_ShowsNoneOpenExpired_WithoutLink_AndInvitesListNamesTheCook()
    {
        var cook = await OwnerlessCookAsync(fixture);
        Assert.Equal("none", (await GetStateAsync(cook.Id))["state"]!.GetValue<string>());

        var link = await LinkAsync(fixture, cook.Id, "+998901234567");
        var open = await GetStateAsync(cook.Id);
        Assert.Equal("open", open["state"]!.GetValue<string>());
        Assert.Equal(link.InviteId, open["inviteId"]!.GetValue<long>());
        Assert.NotNull(open["createdByName"]);
        Assert.NotNull(open["createdAt"]);
        Assert.Equal(link.ExpiresAt, open["expiresAt"]!.GetValue<DateTimeOffset>());
        Assert.Equal("+998901234567", open["expectedPhone"]!.GetValue<string>());
        Assert.Null(open["link"]);

        var support = AdminToken(Services, await SilentAdminAsync(Services, AdminRole.Support), AdminRole.Support);
        Assert.DoesNotContain("901234567", (await GetStateAsync(cook.Id, support))["expectedPhone"]!.GetValue<string>(), StringComparison.Ordinal);

        using (var client = fixture.CreateClient(await OwnerTokenAsync(Services)))
        {
            var items = JsonNode.Parse(await client.GetStringAsync("/api/admin/invites", Ct))!["items"]!.AsArray();
            var row = items.Single(item => item!["id"]!.GetValue<long>() == link.InviteId)!;
            Assert.Equal("cook_handover", row["type"]!.GetValue<string>());
            Assert.Equal(cook.Id, row["cookId"]!.GetValue<long>());
            Assert.Equal(cook.Name, row["cookName"]!.GetValue<string>());
        }

        await ExpireAsync(Services, link.InviteId);
        Assert.Equal("expired", (await GetStateAsync(cook.Id))["state"]!.GetValue<string>());
    }

    [Fact]
    public async Task GetHandover_ForACookWithOwnerAndNoLink_IsNone()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);

        Assert.Equal("none", (await GetStateAsync(cook.CookId))["state"]!.GetValue<string>());
    }
}
