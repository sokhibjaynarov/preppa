using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Billing;
using Oshpazim.Api.Tests.Billing;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Billing.BillingSeed;
using Stats = Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>
/// Step 14 follow-up: "Blokdan chiqarish" restores the status from before the block, then applies the billing recovery
/// rule of "to'landi" (<c>CookStatusRecovery</c>), so a debt paid during the block is not left as past_due.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class CookUnblockRecoveryTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private async Task<HttpClient> OwnerAsync() => fixture.CreateClient(await Stats.AdminTokenAsync(Services, AdminRole.Owner));

    private static async Task PostOkAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task PastDue_DebtPaidDuringBlock_UnblocksAsActive_AndStaysActive()
    {
        var now = DateTimeOffset.UtcNow;
        var cook = await CookAsync(Services, CookStatus.PastDue, lastActiveAt: now);
        var invoice = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 10, 1), now.AddDays(-10));
        using var owner = await OwnerAsync();

        await PostOkAsync(owner, $"/api/admin/cooks/{cook.CookId}/block", new { reason = "Qarz" });
        await PostOkAsync(owner, $"/api/admin/invoices/{invoice.Id}/mark-paid", new { method = "cash" });
        await PostOkAsync(owner, $"/api/admin/cooks/{cook.CookId}/unblock", new { reason = "To'ladi" });

        Assert.Equal(CookStatus.Active, (await LoadCookAsync(Services, cook.CookId)).Status);
        var audit = await Stats.WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(entry => entry.CookId == cook.CookId && entry.Action == "cook.unblock", Ct));
        Assert.Equal("active", JsonDocument.Parse(audit.After!).RootElement.GetProperty("status").GetString());

        // The daily job finds nothing overdue.
        await Services.GetRequiredService<TrialAndDueChecks>().RunOnceAsync(now.AddDays(1), [cook.CookId], Ct);
        Assert.Equal(CookStatus.Active, (await LoadCookAsync(Services, cook.CookId)).Status);
    }

    [Fact]
    public async Task PastDue_StillOverdue_UnblocksAsPastDue()
    {
        var now = DateTimeOffset.UtcNow;
        var cook = await CookAsync(Services, CookStatus.PastDue, lastActiveAt: now);
        await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 10, 1), now.AddDays(-10));
        using var owner = await OwnerAsync();

        await PostOkAsync(owner, $"/api/admin/cooks/{cook.CookId}/block", new { reason = "Qarz" });
        await PostOkAsync(owner, $"/api/admin/cooks/{cook.CookId}/unblock", new { reason = "Kelishdik" });

        Assert.Equal(CookStatus.PastDue, (await LoadCookAsync(Services, cook.CookId)).Status);
    }

    [Fact]
    public async Task Trial_PaidDuringBlock_UnblocksAsActive_UnpaidTrialStaysTrial()
    {
        var now = DateTimeOffset.UtcNow;
        var paid = await CookAsync(Services, CookStatus.Trial, trialEndsAt: now.AddDays(5), lastActiveAt: now);
        var invoice = await InvoiceAsync(Services, paid.CookId, new DateOnly(2026, 11, 1), now.AddDays(3));
        var unpaid = await CookAsync(Services, CookStatus.Trial, trialEndsAt: now.AddDays(5), lastActiveAt: now);
        using var owner = await OwnerAsync();

        await PostOkAsync(owner, $"/api/admin/cooks/{paid.CookId}/block", new { reason = "Tekshiruv" });
        await PostOkAsync(owner, $"/api/admin/cooks/{unpaid.CookId}/block", new { reason = "Tekshiruv" });
        await PostOkAsync(owner, $"/api/admin/invoices/{invoice.Id}/mark-paid", new { method = "card" });
        await PostOkAsync(owner, $"/api/admin/cooks/{paid.CookId}/unblock", new { reason = "Tayyor" });
        await PostOkAsync(owner, $"/api/admin/cooks/{unpaid.CookId}/unblock", new { reason = "Tayyor" });

        Assert.Equal(CookStatus.Active, (await LoadCookAsync(Services, paid.CookId)).Status);
        Assert.Equal(CookStatus.Trial, (await LoadCookAsync(Services, unpaid.CookId)).Status);
    }

    [Fact]
    public async Task Active_WithOverdueInvoice_UnblocksAsActive_TheJobDecidesPastDue()
    {
        var now = DateTimeOffset.UtcNow;
        var cook = await CookAsync(Services, CookStatus.Active, lastActiveAt: now);
        await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 10, 1), now.AddDays(-1));
        using var owner = await OwnerAsync();

        await PostOkAsync(owner, $"/api/admin/cooks/{cook.CookId}/block", new { reason = "Tekshiruv" });
        await PostOkAsync(owner, $"/api/admin/cooks/{cook.CookId}/unblock", new { reason = "Tayyor" });

        Assert.Equal(CookStatus.Active, (await LoadCookAsync(Services, cook.CookId)).Status);
        Assert.Equal(InvoiceStatus.Pending, (await InvoicesAsync(Services, cook.CookId)).Single().Status);
    }
}
