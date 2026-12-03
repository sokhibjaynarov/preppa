using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Tests.Auth;

/// <summary>SPEC acceptance: support cannot modify an invoice (403); the owner can, with an audit trail.</summary>
public sealed class RoleAuthorizationTests(ApiPostgresFixture fixture)
{
    private static readonly object CashBody = new { method = "cash" };

    private string AdminToken(SeededAdmin admin, string role) =>
        fixture.Services.GetRequiredService<JwtIssuer>().IssueAdmin(admin.UserId, admin.TelegramId, role).Token;

    private async Task<string> NewAdminTokenAsync(AdminRole role)
    {
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, role);
        return AdminToken(admin, role == AdminRole.Owner ? Roles.Owner : Roles.Support);
    }

    private async Task<(Invoice Invoice, List<AuditLogEntry> Audit)> LoadAsync(long invoiceId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var invoice = await db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(i => i.Id == invoiceId);
        var entityId = invoiceId.ToString(CultureInfo.InvariantCulture);
        var audit = await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .Where(a => a.Entity == "invoice" && a.EntityId == entityId).ToListAsync();
        return (invoice, audit);
    }

    [Fact]
    public async Task Support_MarkInvoicePaid_Returns403_AndInvoiceUnchanged()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var invoiceId = await ApiSeed.SeedInvoiceAsync(fixture.Services, cook.CookId);

        using var client = fixture.CreateClient(await NewAdminTokenAsync(AdminRole.Support));
        var response = await client.PostAsJsonAsync($"/api/admin/invoices/{invoiceId}/mark-paid", CashBody, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var (invoice, audit) = await LoadAsync(invoiceId);
        Assert.Equal(InvoiceStatus.Pending, invoice.Status);
        Assert.Null(invoice.PaidAt);
        Assert.Empty(audit);
    }

    [Fact]
    public async Task Owner_MarkInvoicePaid_SetsPaidAndWritesAudit()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var invoiceId = await ApiSeed.SeedInvoiceAsync(fixture.Services, cook.CookId);
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var started = fixture.Services.GetRequiredService<TimeProvider>().GetUtcNow();

        using var client = fixture.CreateClient(AdminToken(admin, Roles.Owner));
        var response = await client.PostAsJsonAsync($"/api/admin/invoices/{invoiceId}/mark-paid", CashBody, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("paid", body.RootElement.GetProperty("status").GetString());
        Assert.Equal("cash", body.RootElement.GetProperty("method").GetString());
        Assert.Equal(cook.CookId, body.RootElement.GetProperty("cookId").GetInt64());

        var (invoice, audit) = await LoadAsync(invoiceId);
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);
        Assert.Equal(PaymentMethod.Cash, invoice.Method);
        Assert.True(invoice.PaidAt >= started);

        var entry = Assert.Single(audit);
        Assert.Equal(AuditActorType.Owner, entry.ActorType);
        Assert.Equal(admin.UserId, entry.ActorUserId);
        Assert.Equal(cook.CookId, entry.CookId);
        Assert.Equal("invoice.mark_paid", entry.Action);

        using var before = JsonDocument.Parse(entry.Before!);
        Assert.Equal("pending", before.RootElement.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, before.RootElement.GetProperty("paid_at").ValueKind);
        Assert.Equal(JsonValueKind.Null, before.RootElement.GetProperty("method").ValueKind);

        using var after = JsonDocument.Parse(entry.After!);
        Assert.Equal("paid", after.RootElement.GetProperty("status").GetString());
        Assert.Equal("cash", after.RootElement.GetProperty("method").GetString());
        Assert.NotEqual(JsonValueKind.Null, after.RootElement.GetProperty("paid_at").ValueKind);
    }

    [Fact]
    public async Task Owner_MarkPaidTwice_Returns409()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var invoiceId = await ApiSeed.SeedInvoiceAsync(fixture.Services, cook.CookId);

        using var client = fixture.CreateClient(await NewAdminTokenAsync(AdminRole.Owner));
        var first = await client.PostAsJsonAsync($"/api/admin/invoices/{invoiceId}/mark-paid", CashBody, TestContext.Current.CancellationToken);
        var second = await client.PostAsJsonAsync($"/api/admin/invoices/{invoiceId}/mark-paid", CashBody, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Single((await LoadAsync(invoiceId)).Audit);
    }

    [Fact]
    public async Task Owner_MarkPaidUnknownInvoice_Returns404()
    {
        using var client = fixture.CreateClient(await NewAdminTokenAsync(AdminRole.Owner));
        var response = await client.PostAsJsonAsync("/api/admin/invoices/999999999/mark-paid", CashBody, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task MiniAppCookToken_OnAdminEndpoint_Returns403()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var invoiceId = await ApiSeed.SeedInvoiceAsync(fixture.Services, cook.CookId);
        var token = fixture.Services.GetRequiredService<JwtIssuer>()
            .IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, [Roles.Customer, Roles.Cook]).Token;

        using var client = fixture.CreateClient(token);
        var response = await client.PostAsJsonAsync($"/api/admin/invoices/{invoiceId}/mark-paid", CashBody, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(InvoiceStatus.Pending, (await LoadAsync(invoiceId)).Invoice.Status);
    }

    [Fact]
    public async Task NoToken_OnAdminEndpoint_Returns401()
    {
        using var client = fixture.CreateClient();
        var response = await client.PostAsJsonAsync("/api/admin/invoices/1/mark-paid", CashBody, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Owner_ConcurrentMarkPaid_OneWins_OneAuditRow()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var invoiceId = await ApiSeed.SeedInvoiceAsync(fixture.Services, cook.CookId);
        var token = await NewAdminTokenAsync(AdminRole.Owner);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var client = fixture.CreateClient(token);
            return (await client.PostAsJsonAsync($"/api/admin/invoices/{invoiceId}/mark-paid", CashBody, TestContext.Current.CancellationToken)).StatusCode;
        }));

        Assert.Equal(1, responses.Count(code => code == HttpStatusCode.OK));
        Assert.Equal(7, responses.Count(code => code == HttpStatusCode.Conflict));
        var (invoice, audit) = await LoadAsync(invoiceId);
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);
        var entry = Assert.Single(audit);
        using var before = JsonDocument.Parse(entry.Before!);
        Assert.Equal("pending", before.RootElement.GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"method":null}""")]
    [InlineData("""{"method":"bitcoin"}""")]
    [InlineData("""{"method":0}""")]
    public async Task Owner_MarkPaidWithInvalidMethod_Returns400_AndInvoiceUnchanged(string json)
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var invoiceId = await ApiSeed.SeedInvoiceAsync(fixture.Services, cook.CookId);

        using var client = fixture.CreateClient(await NewAdminTokenAsync(AdminRole.Owner));
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        var response = await client.PostAsync($"/api/admin/invoices/{invoiceId}/mark-paid", content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var (invoice, audit) = await LoadAsync(invoiceId);
        Assert.Equal(InvoiceStatus.Pending, invoice.Status);
        Assert.Empty(audit);
    }
}
