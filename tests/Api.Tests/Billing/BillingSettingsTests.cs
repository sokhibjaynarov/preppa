using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Billing;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Billing;

/// <summary>
/// The billing settings (plan decisions 5, 10, 14): the platform card a cook pays to, owner only (the payment term lives on the Settings page). The
/// card is stored as the owner typed it (grouped by 4), shown in full only to the owner, masked in the audit log and
/// never logged.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class BillingSettingsTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private async Task<HttpClient> AdminAsync(AdminRole role) => fixture.CreateClient(await AdminTokenAsync(Services, role));

    private sealed record SettingsView(string? CardNumber, string? CardHolder);

    [Fact]
    public async Task Owner_SetsCard_AuditMasked_NotLogged()
    {
        using var owner = await AdminAsync(AdminRole.Owner);
        try
        {
            using var put = await owner.PutAsJsonAsync("/api/admin/billing/settings", new { cardNumber = "8600000000000000", cardHolder = "  Sokhib J " }, Ct);
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            Assert.Equal(new SettingsView("8600 0000 0000 0000", "Sokhib J"), await BillingSeed.ReadAsync<SettingsView>(put, Services));
            Assert.Equal(new SettingsView("8600 0000 0000 0000", "Sokhib J"), await owner.GetFromJsonAsync<SettingsView>("/api/admin/billing/settings", Customers.CustomerApi.Json(Services), Ct));

            await WithDbAsync(Services, async db =>
            {
                Assert.Equal(new PlatformPaymentDetails("8600 0000 0000 0000", "Sokhib J"), await BillingSettings.PaymentDetailsAsync(db, Ct));
                var audit = await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).Where(entry => entry.Action == "billing.settings").OrderByDescending(entry => entry.Id).FirstAsync(Ct);
                Assert.Equal(AuditActorType.Owner, audit.ActorType);
                Assert.Contains("8600 **** **** 0000", audit.After);
                Assert.DoesNotContain("8600 0000 0000 0000", audit.After);
                Assert.DoesNotContain("due_days", audit.After);
            });
            Assert.DoesNotContain(fixture.Logs.Entries, entry => entry.Contains("8600 0000 0000 0000", StringComparison.Ordinal) || entry.Contains("8600000000000000", StringComparison.Ordinal));

            // Cleared: no card.
            using var clear = await owner.PutAsJsonAsync("/api/admin/billing/settings", new { cardNumber = (string?)null, cardHolder = (string?)null }, Ct);
            Assert.Equal(new SettingsView(null, null), await BillingSeed.ReadAsync<SettingsView>(clear, Services));
        }
        finally
        {
            await BillingSeed.CardAsync(Services);
        }
    }

    [Theory]
    [InlineData("""{"cardNumber":"8600 1234"}""", "cardNumber")]
    [InlineData("""{"cardNumber":"8600-1234-5678-901x"}""", "cardNumber")]
    [InlineData("""{"cardNumber":"86000000000000003"}""", "cardNumber")]
    [InlineData("""{"cardHolder":"Ali"}""", "cardHolder")]
    public async Task Invalid_Returns400(string json, string field)
    {
        using var owner = await AdminAsync(AdminRole.Owner);
        using var response = await owner.PutAsync("/api/admin/billing/settings", new StringContent(json, System.Text.Encoding.UTF8, "application/json"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"\"{field}\"", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Support_GetsNothing()
    {
        using var support = await AdminAsync(AdminRole.Support);
        using var get = await support.GetAsync("/api/admin/billing/settings", Ct);
        using var put = await support.PutAsJsonAsync("/api/admin/billing/settings", new { cardNumber = "8600000000000000" }, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, get.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);
    }
}
