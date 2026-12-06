using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Admin;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>
/// Step 14, Task 5: "Bloklash" / "Blokdan chiqarish" (owner only, reason required, audited) and the cook card's
/// "Telegram'da yozish" link (support never gets the hidden phone through it).
/// </summary>
public sealed class CookBlockTests(ApiPostgresFixture fixture)
{
    private const string Reason = "To'lov muammosi";

    private IServiceProvider Services => fixture.Services;

    private JsonSerializerOptions Json => CustomerApi.Json(Services);

    private async Task<HttpClient> AdminAsync(AdminRole role) => fixture.CreateClient(await AdminTokenAsync(Services, role));

    private Task<HttpResponseMessage> PostAsync(HttpClient client, long cookId, string action, string? reason = Reason) =>
        client.PostAsJsonAsync($"/api/admin/cooks/{cookId}/{action}", new { reason }, Json, Ct);

    private Task<List<AuditLogEntry>> AuditAsync(long cookId, string action) =>
        WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => entry.CookId == cookId && entry.Action == action).OrderBy(entry => entry.Id).AsNoTracking().ToListAsync(Ct));

    private Task<CookStatus> StatusAsync(long cookId) =>
        WithDbAsync(Services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(cook => cook.Id == cookId).Select(cook => cook.Status).SingleAsync(Ct));

    [Fact]
    public async Task Block_SuspendsWithReason_ScheduledMenuBackToDraft_AndAudits()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        var menuId = await MenuAsync(Services, cook.CookId, Today.AddDays(3), MenuStatus.Scheduled);
        using var owner = await AdminAsync(AdminRole.Owner);

        using var response = await PostAsync(owner, cook.CookId, "block", "  " + Reason + "  ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var card = (await response.Content.ReadFromJsonAsync<CookDetailResponse>(Json, Ct))!;
        Assert.Equal(CookStatus.Suspended, card.Status);
        Assert.Equal(CookStatus.Suspended, await StatusAsync(cook.CookId));
        var menuStatus = await WithDbAsync(Services, db => db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).Where(menu => menu.Id == menuId).Select(menu => menu.Status).SingleAsync(Ct));
        Assert.Equal(MenuStatus.Draft, menuStatus);
        var audit = Assert.Single(await AuditAsync(cook.CookId, "cook.block"));
        Assert.Equal(Reason, audit.Reason);
        Assert.Equal(AuditActorType.Owner, audit.ActorType);
        Assert.Equal("active", JsonDocument.Parse(audit.Before!).RootElement.GetProperty("status").GetString());
        Assert.Equal("suspended", JsonDocument.Parse(audit.After!).RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Block_NeedsAReasonOf3To500Characters()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        using var owner = await AdminAsync(AdminRole.Owner);

        foreach (var reason in new[] { null, "", "  ab  ", new string('x', 501) })
        {
            using var response = await PostAsync(owner, cook.CookId, "block", reason);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(CookStatus.Active, await StatusAsync(cook.CookId));
        Assert.Empty(await AuditAsync(cook.CookId, "cook.block"));
    }

    [Fact]
    public async Task Block_AlreadySuspended_Is400()
    {
        var cook = await CookAsync(Services, status: CookStatus.Suspended);
        using var owner = await AdminAsync(AdminRole.Owner);

        using var response = await PostAsync(owner, cook.CookId, "block");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await AuditAsync(cook.CookId, "cook.block"));
    }

    [Fact]
    public async Task Unblock_RestoresPreviousStatus_WhileTheDebtIsStillOverdue()
    {
        var cook = await CookAsync(Services, status: CookStatus.PastDue);
        await Billing.BillingSeed.InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 10, 1), DateTimeOffset.UtcNow.AddDays(-10));
        using var owner = await AdminAsync(AdminRole.Owner);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(owner, cook.CookId, "block")).StatusCode);

        using var response = await PostAsync(owner, cook.CookId, "unblock", "Qarz to'landi");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(CookStatus.PastDue, await StatusAsync(cook.CookId));
        var audit = Assert.Single(await AuditAsync(cook.CookId, "cook.unblock"));
        Assert.Equal("Qarz to'landi", audit.Reason);
        Assert.Equal("suspended", JsonDocument.Parse(audit.Before!).RootElement.GetProperty("status").GetString());
        Assert.Equal("past_due", JsonDocument.Parse(audit.After!).RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Unblock_AfterSuspendThroughTheCookEdit_RestoresThatStatus()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        using var owner = await AdminAsync(AdminRole.Owner);
        using var edit = await owner.PutAsJsonAsync($"/api/admin/cooks/{cook.CookId}", new { status = "suspended", planId = (long?)null, source = (string?)null, notes = (string?)null }, Json, Ct);
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);

        using var response = await PostAsync(owner, cook.CookId, "unblock");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(CookStatus.Active, await StatusAsync(cook.CookId));
    }

    [Fact]
    public async Task Unblock_WithNoHistory_GoesToTrialWhileTrialLasts_ElseActive()
    {
        var onTrial = await CookAsync(Services, status: CookStatus.Suspended, trialEndsAt: DateTimeOffset.UtcNow.AddDays(3));
        var expired = await CookAsync(Services, status: CookStatus.Suspended, trialEndsAt: DateTimeOffset.UtcNow.AddDays(-3));
        using var owner = await AdminAsync(AdminRole.Owner);

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(owner, onTrial.CookId, "unblock")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(owner, expired.CookId, "unblock")).StatusCode);

        Assert.Equal(CookStatus.Trial, await StatusAsync(onTrial.CookId));
        Assert.Equal(CookStatus.Active, await StatusAsync(expired.CookId));
    }

    [Fact]
    public async Task Unblock_NotBlocked_Is400()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        using var owner = await AdminAsync(AdminRole.Owner);

        using var response = await PostAsync(owner, cook.CookId, "unblock");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await AuditAsync(cook.CookId, "cook.unblock"));
    }

    [Fact]
    public async Task Unblock_NeedsAReason()
    {
        var cook = await CookAsync(Services, status: CookStatus.Suspended);
        using var owner = await AdminAsync(AdminRole.Owner);

        using var response = await PostAsync(owner, cook.CookId, "unblock", " ");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(CookStatus.Suspended, await StatusAsync(cook.CookId));
    }

    [Fact]
    public async Task UnknownCook_Is404()
    {
        using var owner = await AdminAsync(AdminRole.Owner);

        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(owner, 999_999_999, "block")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(owner, 999_999_999, "unblock")).StatusCode);
    }

    [Fact]
    public async Task Support_CannotBlockOrUnblock()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        using var support = await AdminAsync(AdminRole.Support);

        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(support, cook.CookId, "block")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(support, cook.CookId, "unblock")).StatusCode);
        Assert.Equal(CookStatus.Active, await StatusAsync(cook.CookId));
    }

    [Fact]
    public async Task TelegramLink_Username_ForBothRoles()
    {
        var cook = await CookAsync(Services, phone: "+998901234512");
        var username = "cook_" + cook.CookId;
        await WithDbAsync(Services, db => db.Users.IgnoreQueryFilters([TenantFilter.Name]).Where(user => user.Id == cook.OwnerUserId)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.Username, username), Ct));
        using var owner = await AdminAsync(AdminRole.Owner);
        using var support = await AdminAsync(AdminRole.Support);

        var ownerCard = (await owner.GetFromJsonAsync<CookDetailResponse>($"/api/admin/cooks/{cook.CookId}", Json, Ct))!;
        var supportCard = (await support.GetFromJsonAsync<CookDetailResponse>($"/api/admin/cooks/{cook.CookId}", Json, Ct))!;

        Assert.Equal("https://t.me/" + username, ownerCard.TelegramLink);
        Assert.Equal("https://t.me/" + username, supportCard.TelegramLink);
    }

    [Fact]
    public async Task TelegramLink_NoUsername_OwnerGetsPhoneLink()
    {
        var cook = await CookAsync(Services, phone: "+998901234512");
        await WithDbAsync(Services, db => db.Users.IgnoreQueryFilters([TenantFilter.Name]).Where(user => user.Id == cook.OwnerUserId)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.Username, (string?)null), Ct));
        using var owner = await AdminAsync(AdminRole.Owner);

        var card = (await owner.GetFromJsonAsync<CookDetailResponse>($"/api/admin/cooks/{cook.CookId}", Json, Ct))!;

        Assert.Equal("https://t.me/+998901234512", card.TelegramLink);
    }

    [Fact]
    public async Task TelegramLink_SupportWithoutUsername_IsNull()
    {
        var cook = await CookAsync(Services, phone: "+998901234512");
        await WithDbAsync(Services, db => db.Users.IgnoreQueryFilters([TenantFilter.Name]).Where(user => user.Id == cook.OwnerUserId)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.Username, (string?)null), Ct));
        using var support = await AdminAsync(AdminRole.Support);

        using var response = await support.GetAsync($"/api/admin/cooks/{cook.CookId}", Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(JsonDocument.Parse(body).RootElement.GetProperty("telegramLink").GetString());
        Assert.DoesNotContain("998901234512", body, StringComparison.Ordinal);
    }
}
