using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Tests.Owner;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Admin;

/// <summary>An open handover link as the owner got it: the only place its token is ever seen.</summary>
internal sealed record HandoverLink(long InviteId, string Link, string Token, DateTimeOffset ExpiresAt);

/// <summary>
/// Cook handover PR2 (docs/superpowers/specs/2026-12-10-cook-handover.md §4 "Topshirish"): ownerless cooks made the way
/// the owner makes them (<c>POST /api/admin/cooks</c>) and their <c>h_</c> links. Owners here are silent (no Telegram
/// id), so only tests that add a Telegram owner get owner alerts.
/// </summary>
internal static class HandoverSeed
{
    public const string LinkPrefix = "https://t.me/" + Telegram.PlatformBotTests.PlatformUsername + "?start=h_";

    public static async Task<string> OwnerTokenAsync(IServiceProvider services) =>
        AdminToken(services, await SilentAdminAsync(services, AdminRole.Owner), AdminRole.Owner);

    /// <summary>An admin-made cook: no owner, no bot, trial not started.</summary>
    public static async Task<(long Id, string Name)> OwnerlessCookAsync(ApiPostgresFixture fixture, string? name = null)
    {
        name ??= OwnerlessSeed.UniqueName("Ixlos food");
        using var client = fixture.CreateClient(await OwnerTokenAsync(fixture.Services));
        using var form = new MultipartFormDataContent { { new StringContent(name), "name" }, { new StringContent("Yunusobod"), "district" } };
        using var response = await client.PostAsync("/api/admin/cooks", form, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!.GetValue<long>(), name);
    }

    public static async Task<HttpResponseMessage> PostLinkAsync(ApiPostgresFixture fixture, string token, long cookId, string? expectedPhone = null)
    {
        using var client = fixture.CreateClient(token);
        return await client.PostAsJsonAsync($"/api/admin/cooks/{cookId}/handover", new { expectedPhone }, Ct);
    }

    public static async Task<HandoverLink> LinkAsync(ApiPostgresFixture fixture, long cookId, string? expectedPhone = null, string? ownerToken = null)
    {
        using var response = await PostLinkAsync(fixture, ownerToken ?? await OwnerTokenAsync(fixture.Services), cookId, expectedPhone);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!;
        var link = body["link"]!.GetValue<string>();
        Assert.StartsWith(LinkPrefix, link, StringComparison.Ordinal);
        return new HandoverLink(body["inviteId"]!.GetValue<long>(), link, link[LinkPrefix.Length..], body["expiresAt"]!.GetValue<DateTimeOffset>());
    }

    public static Task<Invite?> InviteAsync(IServiceProvider services, long inviteId) =>
        WithDbAsync(services, db => db.Invites.AsNoTracking().SingleOrDefaultAsync(invite => invite.Id == inviteId, Ct));

    public static Task ExpireAsync(IServiceProvider services, long inviteId) =>
        WithDbAsync(services, db => db.Invites.Where(invite => invite.Id == inviteId)
            .ExecuteUpdateAsync(set => set.SetProperty(invite => invite.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct));

    public static Task<Domain.Cooks.Cook> CookAsync(IServiceProvider services, long cookId) =>
        WithDbAsync(services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(cook => cook.Id == cookId, Ct));

    public static Task<List<AuditLogEntry>> AuditAsync(IServiceProvider services, long cookId, string action) =>
        WithDbAsync(services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(entry => entry.CookId == cookId && entry.Action == action)
            .OrderBy(entry => entry.Id)
            .ToListAsync(Ct));

    public static Task<long> UserIdAsync(IServiceProvider services, long telegramId) =>
        WithDbAsync(services, db => db.Users.IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.TelegramUserId == telegramId).Select(user => user.Id).SingleAsync(Ct));

    public static string Phone() => ApiSeed.NextPhone();
}
