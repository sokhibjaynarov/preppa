using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Admin;

/// <summary>
/// The cook card's edit changes only what it sends, and refuses (409, nothing saved) when the value the admin was
/// looking at has changed meanwhile.
/// </summary>
public sealed class CookUpdateConflictTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private async Task<HttpClient> OwnerAsync() => fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Owner));

    private Task<Cook> CookRowAsync(long id) => WithDbAsync(Services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
        .AsNoTracking().SingleAsync(cook => cook.Id == id, Ct));

    private Task SetAsync(long id, Action<Cook> change) => WithDbAsync(Services, async db =>
    {
        change(await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(cook => cook.Id == id, Ct));
        await db.SaveChangesAsync(Ct);
    });

    private static async Task<string?> TitleAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["title"]?.GetValue<string>();

    [Fact]
    public async Task Update_WithOnlyNotes_LeavesEverythingElse()
    {
        var cook = await CookAsync(Services, status: CookStatus.Trial);
        var plan = await PlanAsync(Services, 99_000, 0);
        await SetAsync(cook.CookId, row => (row.Status, row.PlanId, row.Source) = (CookStatus.Suspended, plan, "olx"));
        using var owner = await OwnerAsync();

        using var response = await owner.PutAsJsonAsync($"/api/admin/cooks/{cook.CookId}", new { notes = "Qayta qo'ng'iroq" }, Ct);

        response.EnsureSuccessStatusCode();
        var row = await CookRowAsync(cook.CookId);
        Assert.Equal((CookStatus.Suspended, (long?)plan, "olx", "Qayta qo'ng'iroq"), (row.Status, row.PlanId, row.Source, row.Notes));
    }

    [Fact]
    public async Task Update_NullStillClears_AndANullStatusIsRefused()
    {
        var cook = await CookAsync(Services);
        await SetAsync(cook.CookId, row => (row.Source, row.Notes) = ("olx", "eski"));
        using var owner = await OwnerAsync();

        using var cleared = await owner.PutAsJsonAsync($"/api/admin/cooks/{cook.CookId}", new { notes = (string?)null }, Ct);
        using var noStatus = await owner.PutAsJsonAsync($"/api/admin/cooks/{cook.CookId}", new { status = (string?)null }, Ct);

        cleared.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, noStatus.StatusCode);
        var row = await CookRowAsync(cook.CookId);
        Assert.Equal(("olx", null), (row.Source, row.Notes));
    }

    [Fact]
    public async Task Update_StaleStatus_IsRefusedAndNothingIsSaved()
    {
        var cook = await CookAsync(Services, status: CookStatus.Active);
        await SetAsync(cook.CookId, row => row.Status = CookStatus.Suspended);
        using var owner = await OwnerAsync();

        using var response = await owner.PutAsJsonAsync(
            $"/api/admin/cooks/{cook.CookId}", new { status = "past_due", expectedStatus = "active", notes = "yangi" }, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("status_changed", await TitleAsync(response));
        var row = await CookRowAsync(cook.CookId);
        Assert.Equal((CookStatus.Suspended, null), (row.Status, row.Notes));
    }

    [Fact]
    public async Task Update_StalePlan_IsRefused_AndAnExpectedNoPlanIsChecked()
    {
        var cook = await CookAsync(Services);
        var first = await PlanAsync(Services, 99_000, 0);
        var second = await PlanAsync(Services, 199_000, 0);
        using var owner = await OwnerAsync();

        using var fromNone = await owner.PutAsJsonAsync(
            $"/api/admin/cooks/{cook.CookId}", new { planId = first, expectedPlanId = (long?)null }, Ct);
        using var stale = await owner.PutAsJsonAsync(
            $"/api/admin/cooks/{cook.CookId}", new { planId = second, expectedPlanId = (long?)null }, Ct);

        fromNone.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("plan_changed", await TitleAsync(stale));
        Assert.Equal(first, (await CookRowAsync(cook.CookId)).PlanId);
    }

    [Fact]
    public async Task ExtendTrial_StaleEnd_IsRefused_AndTheShownEndWorks()
    {
        var cook = await CookAsync(Services, status: CookStatus.Trial, trialEndsAt: DateTimeOffset.UtcNow.AddDays(2));
        var shown = (await CookRowAsync(cook.CookId)).TrialEndsAt!.Value;
        using var owner = await OwnerAsync();
        var url = $"/api/admin/cooks/{cook.CookId}/extend-trial";

        using var first = await owner.PostAsJsonAsync(url, new { days = 7, expectedTrialEndsAt = shown }, Ct);
        using var second = await owner.PostAsJsonAsync(url, new { days = 7, expectedTrialEndsAt = shown }, Ct);

        first.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("trial_changed", await TitleAsync(second));
        Assert.Equal(shown.AddDays(7), (await CookRowAsync(cook.CookId)).TrialEndsAt!.Value);
    }
}
