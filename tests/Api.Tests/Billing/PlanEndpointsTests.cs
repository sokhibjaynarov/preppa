using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Billing;

/// <summary>
/// Step 11 plans (SPEC "Super-admin panel" 5 "Billing": name, monthly price, per-order price, trial days): the owner
/// creates and edits them (with audit), support cannot; a plan is deactivated, never deleted; an inactive plan cannot
/// be given to a cook; a price change leaves existing invoices as they are (plan decisions 1, 13).
/// </summary>
public sealed class PlanEndpointsTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private JsonSerializerOptions Json => CustomerApi.Json(Services);

    private async Task<HttpClient> AdminAsync(AdminRole role) => fixture.CreateClient(await AdminTokenAsync(Services, role));

    private static string NewName() => "Tarif " + Guid.NewGuid().ToString("N")[..8];

    private sealed record PlanView(long Id, string Name, long MonthlyPrice, long PerOrderPrice, int TrialDays, bool Active, int Cooks);

    [Fact]
    public async Task Owner_CreatesAndEditsAPlan_WithAudit()
    {
        using var owner = await AdminAsync(AdminRole.Owner);
        var name = NewName();

        using var created = await owner.PostAsJsonAsync("/api/admin/plans", new { name = "  " + name + " ", monthlyPrice = 150_000, perOrderPrice = 1_000, trialDays = 14 }, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var plan = (await created.Content.ReadFromJsonAsync<PlanView>(Json, Ct))!;
        Assert.Equal(new PlanView(plan.Id, name, 150_000, 1_000, 14, true, 0), plan);

        using var updated = await owner.PutAsJsonAsync($"/api/admin/plans/{plan.Id}", new { name, monthlyPrice = 160_000, perOrderPrice = 0, trialDays = 7, active = false }, Ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(new PlanView(plan.Id, name, 160_000, 0, 7, false, 0), await updated.Content.ReadFromJsonAsync<PlanView>(Json, Ct));

        var listed = (await owner.GetFromJsonAsync<List<PlanView>>("/api/admin/plans", Json, Ct))!;
        Assert.Contains(listed, row => row.Id == plan.Id && !row.Active);

        var audit = await WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => entry.Entity == "plan" && entry.EntityId == plan.Id.ToString())
            .OrderBy(entry => entry.Id).ToListAsync(Ct));
        Assert.Equal(["plan.create", "plan.update"], audit.Select(entry => entry.Action));
        Assert.All(audit, entry => Assert.Equal(AuditActorType.Owner, entry.ActorType));
        Assert.Contains("160000", audit[1].After);
        Assert.Contains("150000", audit[1].Before);
    }

    [Fact]
    public async Task Create_WithoutItsAuditRow_SavesNoPlan()
    {
        var admin = await SilentAdminAsync(Services, AdminRole.Owner);
        using var owner = fixture.CreateClient(AdminToken(Services, admin, AdminRole.Owner));
        var plan = new { name = NewName(), monthlyPrice = 150_000, perOrderPrice = 0, trialDays = 14 };

        await using (await RefusedInserts.IntoAsync(Services, "audit_log", $"NEW.action = 'plan.create' AND NEW.actor_user_id = {admin.UserId}"))
        {
            await Assert.ThrowsAnyAsync<Exception>(async () => (await owner.PostAsJsonAsync("/api/admin/plans", plan, Ct)).EnsureSuccessStatusCode());
        }

        Assert.False(await WithDbAsync(Services, db => db.Plans.AnyAsync(row => row.Name == plan.name, Ct)));

        // Nothing is left behind: the same plan can be saved now.
        using var again = await owner.PostAsJsonAsync("/api/admin/plans", plan, Ct);
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    [Fact]
    public async Task Edit_WithoutItsAuditRow_LeavesThePlanAsItWas()
    {
        var planId = await PlanAsync(Services, 100_000, 0);
        using var owner = await AdminAsync(AdminRole.Owner);
        var edit = new { name = NewName(), monthlyPrice = 170_000, perOrderPrice = 500, trialDays = 7, active = false };
        var before = await WithDbAsync(Services, db => db.Plans.AsNoTracking().SingleAsync(row => row.Id == planId, Ct));

        await using (await RefusedInserts.IntoAsync(Services, "audit_log", $"NEW.action = 'plan.update' AND NEW.entity_id = '{planId}'"))
        {
            await Assert.ThrowsAnyAsync<Exception>(async () => (await owner.PutAsJsonAsync($"/api/admin/plans/{planId}", edit, Ct)).EnsureSuccessStatusCode());
        }

        var after = await WithDbAsync(Services, db => db.Plans.AsNoTracking().SingleAsync(row => row.Id == planId, Ct));
        Assert.Equal((before.Name, before.MonthlyPrice, before.PerOrderPrice, before.TrialDays, before.Active),
            (after.Name, after.MonthlyPrice, after.PerOrderPrice, after.TrialDays, after.Active));
    }

    [Fact]
    public async Task Support_CannotCreateOrEdit_ButSeesTheList()
    {
        var planId = await PlanAsync(Services, 100_000, 0);
        using var support = await AdminAsync(AdminRole.Support);

        using var create = await support.PostAsJsonAsync("/api/admin/plans", new { name = NewName(), monthlyPrice = 1, perOrderPrice = 0, trialDays = 14 }, Ct);
        using var edit = await support.PutAsJsonAsync($"/api/admin/plans/{planId}", new { name = NewName(), monthlyPrice = 1, perOrderPrice = 0, trialDays = 14, active = true }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);
        Assert.Equal(100_000, await WithDbAsync(Services, db => db.Plans.Where(plan => plan.Id == planId).Select(plan => plan.MonthlyPrice).SingleAsync(Ct)));

        using var list = await support.GetAsync("/api/admin/plans", Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
    }

    public static TheoryData<string, string> BadPlans() => new()
    {
        { """{"name":"","monthlyPrice":1,"perOrderPrice":0,"trialDays":14}""", "name" },
        { """{"monthlyPrice":1,"perOrderPrice":0,"trialDays":14}""", "name" },
        { $$"""{"name":"{{new string('a', 65)}}","monthlyPrice":1,"perOrderPrice":0,"trialDays":14}""", "name" },
        { """{"name":"X","monthlyPrice":-1,"perOrderPrice":0,"trialDays":14}""", "monthlyPrice" },
        { """{"name":"X","monthlyPrice":10000001,"perOrderPrice":0,"trialDays":14}""", "monthlyPrice" },
        { """{"name":"X","perOrderPrice":0,"trialDays":14}""", "monthlyPrice" },
        { """{"name":"X","monthlyPrice":1,"perOrderPrice":100001,"trialDays":14}""", "perOrderPrice" },
        { """{"name":"X","monthlyPrice":1,"trialDays":14}""", "perOrderPrice" },
        { """{"name":"X","monthlyPrice":1,"perOrderPrice":0,"trialDays":91}""", "trialDays" },
        { """{"name":"X","monthlyPrice":1,"perOrderPrice":0}""", "trialDays" },
    };

    [Theory]
    [MemberData(nameof(BadPlans))]
    public async Task InvalidPlan_Returns400_WithTheField(string json, string field)
    {
        using var owner = await AdminAsync(AdminRole.Owner);
        using var response = await owner.PostAsync("/api/admin/plans", new StringContent(json, System.Text.Encoding.UTF8, "application/json"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.True(body.RootElement.GetProperty("errors").TryGetProperty(field, out _), $"no error for {field}: {body.RootElement}");
    }

    [Fact]
    public async Task DuplicateName_IgnoringCase_Returns400()
    {
        using var owner = await AdminAsync(AdminRole.Owner);
        var name = NewName();
        using var first = await owner.PostAsJsonAsync("/api/admin/plans", new { name, monthlyPrice = 1, perOrderPrice = 0, trialDays = 14 }, Ct);
        var other = (await (await owner.PostAsJsonAsync("/api/admin/plans", new { name = NewName(), monthlyPrice = 1, perOrderPrice = 0, trialDays = 14 }, Ct))
            .Content.ReadFromJsonAsync<PlanView>(Json, Ct))!;

        using var second = await owner.PostAsJsonAsync("/api/admin/plans", new { name = name.ToUpperInvariant(), monthlyPrice = 1, perOrderPrice = 0, trialDays = 14 }, Ct);
        using var rename = await owner.PutAsJsonAsync($"/api/admin/plans/{other.Id}", new { name = name.ToLowerInvariant(), monthlyPrice = 1, perOrderPrice = 0, trialDays = 14, active = true }, Ct);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, rename.StatusCode);
        Assert.Contains("\"name\"", await rename.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task UnknownPlan_Returns404_AndThereIsNoDelete()
    {
        using var owner = await AdminAsync(AdminRole.Owner);
        using var edit = await owner.PutAsJsonAsync("/api/admin/plans/999999999", new { name = NewName(), monthlyPrice = 1, perOrderPrice = 0, trialDays = 14, active = true }, Ct);
        var planId = await PlanAsync(Services, 1, 0);
        using var delete = await owner.DeleteAsync($"/api/admin/plans/{planId}", Ct);

        Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, delete.StatusCode);
    }

    [Fact]
    public async Task InactivePlan_CannotBeGivenToACook_ButItsCooksKeepIt()
    {
        var planId = await PlanAsync(Services, 100_000, 0);
        var keeps = await CookAsync(Services, status: CookStatus.Active, planId: planId);
        var newcomer = await CookAsync(Services, status: CookStatus.Trial);
        using var owner = await AdminAsync(AdminRole.Owner);
        await WithDbAsync(Services, db => db.Plans.Where(plan => plan.Id == planId).ExecuteUpdateAsync(set => set.SetProperty(plan => plan.Active, false), Ct));

        using var give = await owner.PutAsJsonAsync($"/api/admin/cooks/{newcomer.CookId}", new { status = "trial", planId }, Ct);
        using var keep = await owner.PutAsJsonAsync($"/api/admin/cooks/{keeps.CookId}", new { status = "active", planId, notes = "ok" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, give.StatusCode);
        Assert.Contains("planId", await give.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.OK, keep.StatusCode);
        var plans = await owner.GetFromJsonAsync<List<PlanView>>("/api/admin/plans", Json, Ct);
        Assert.Equal(1, plans!.Single(plan => plan.Id == planId).Cooks);
    }

    [Fact]
    public async Task PriceChange_LeavesExistingInvoicesAlone()
    {
        var planId = await PlanAsync(Services, 100_000, 1_000);
        var cook = await CookAsync(Services, status: CookStatus.Active, planId: planId);
        var invoiceId = await WithDbAsync(Services, async db =>
        {
            var invoice = new Invoice
            {
                CookId = cook.CookId, PeriodStart = new DateOnly(2026, 10, 1), PeriodEnd = new DateOnly(2026, 11, 1), Amount = 103_000,
                PlanId = planId, MonthlyPrice = 100_000, PerOrderPrice = 1_000, OrderCount = 3, DueAt = DateTimeOffset.UtcNow.AddDays(7),
            };
            db.Invoices.Add(invoice);
            await db.SaveChangesAsync(Ct);
            return invoice.Id;
        });
        using var owner = await AdminAsync(AdminRole.Owner);
        var name = await WithDbAsync(Services, db => db.Plans.Where(plan => plan.Id == planId).Select(plan => plan.Name).SingleAsync(Ct));

        using var response = await owner.PutAsJsonAsync($"/api/admin/plans/{planId}", new { name, monthlyPrice = 200_000, perOrderPrice = 5_000, trialDays = 14, active = true }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var invoice = await WithDbAsync(Services, db => db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(row => row.Id == invoiceId, Ct));
        Assert.Equal((103_000L, 100_000L, 1_000L, 3L), (invoice.Amount, invoice.MonthlyPrice, invoice.PerOrderPrice, invoice.OrderCount));
    }
}
