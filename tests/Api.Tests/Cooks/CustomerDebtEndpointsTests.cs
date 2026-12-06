using System.Text.Json.Nodes;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Cooks;

/// <summary>
/// Step 10 "Mijozlar va qarzlar" (SPEC "Oshpaz paneli" 8): the list with every customer's debt (debtors first), the
/// customer card (the same number as the customer's "Qarzim"), payment by total amount, the credit limit, and the
/// weekly reminder switch in the settings.
/// </summary>
public sealed class CustomerDebtEndpointsTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task List_DebtorsFirst_DebtOnly_AndSearch()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await CustomerApi.CustomerAsync(Services, world, firstName: "Anvar"); // no orders, first by name
        var (dilnoza, _) = await OrderAsync(fixture, world, "Dilnoza");
        await CloseMenuAsync(Services, world);
        using var cook = CookClient(fixture, world.Cook);

        var byDebt = await GetAsync<List<CookCustomerListItem>>(cook, "/api/cook/customers?sort=debt");
        Assert.Equal("Dilnoza", byDebt[0].FirstName);
        Assert.Equal((35_000L, -35_000L, 0L, (long?)null), (byDebt[0].Debt, byDebt[0].LedgerBalance, byDebt[0].OpenCreditOrders, byDebt[0].CreditLimit));
        Assert.Contains(byDebt, row => row.FirstName == "Anvar" && row.Debt == 0);

        var debtors = await GetAsync<List<CookCustomerListItem>>(cook, "/api/cook/customers?debtOnly=true");
        Assert.Equal([dilnoza.ProfileId!.Value], debtors.Select(row => row.Id));

        var search = await GetAsync<List<CookCustomerListItem>>(cook, "/api/cook/customers?query=anv&sort=debt");
        Assert.Equal(["Anvar"], search.Select(row => row.FirstName));

        // The default order (the order form's customer picker) stays by name.
        Assert.Equal("Anvar", (await GetAsync<List<CookCustomerListItem>>(cook, "/api/cook/customers"))[0].FirstName);
    }

    [Fact]
    public async Task Card_ShowsTheSameDebtAsTheCustomersQarzim()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var (customer, orderId) = await OrderAsync(fixture, world, "Dilnoza");
        await CloseMenuAsync(Services, world);
        using var cook = CookClient(fixture, world.Cook);

        var card = await GetAsync<CustomerDebtDetail>(cook, $"/api/cook/customers/{customer.ProfileId}/debt");

        using var customerClient = fixture.CreateClient(customer.Token);
        var balance = await CustomerApi.GetAsync<BalanceView>(Services, customerClient, "/api/customer/balance");
        Assert.Equal(balance.Debt, card.Debt);
        Assert.Equal(35_000, card.Debt);
        var unpaid = Assert.Single(card.UnpaidOrders);
        Assert.Equal((orderId, 35_000L, 0L, 35_000L), (unpaid.OrderId, unpaid.Total, unpaid.Paid, unpaid.Remaining));
        Assert.Empty(card.Payments);
        Assert.False(card.CanMessage);
    }

    [Fact]
    public async Task Payment_Partial_Repeat_OverTheDebt_AndBadInput()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var (customer, orderId) = await OrderAsync(fixture, world, "Dilnoza");
        await CloseMenuAsync(Services, world);
        using var cook = CookClient(fixture, world.Cook);
        var path = $"/api/cook/customers/{customer.ProfileId}/payments";
        var id = Guid.NewGuid();

        using var first = await PostAsync(cook, path, new { clientRequestId = id, amount = 10_000, method = "cash", note = "naqd" });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var paid = await CustomerApi.ReadAsync<PaymentRecordedResponse>(Services, first);
        var line = Assert.Single(paid.Allocations);
        Assert.Equal((orderId, 10_000L, false, 25_000L), (line.OrderId, line.Amount, line.Settles, line.Remaining));
        Assert.Equal(25_000, paid.Debt);

        using var repeat = await PostAsync(cook, path, new { clientRequestId = id, amount = 10_000, method = "cash" });
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(paid.PaymentId, (await CustomerApi.ReadAsync<PaymentRecordedResponse>(Services, repeat)).PaymentId);

        using (var over = await PostAsync(cook, path, new { clientRequestId = Guid.NewGuid(), amount = 25_001, method = "cash" }))
        {
            await CustomerApi.AssertProblemAsync(over, HttpStatusCode.Conflict, "payment_exceeds_debt");
        }

        foreach (var body in new object[]
                 {
                     new { clientRequestId = Guid.NewGuid(), amount = 0, method = "cash" },
                     new { clientRequestId = Guid.NewGuid(), amount = -100, method = "cash" },
                     new { clientRequestId = Guid.NewGuid(), amount = 1_000, method = "click" },
                     new { clientRequestId = Guid.NewGuid(), amount = 1_000, method = "cash", note = new string('x', 201) },
                 })
        {
            using var bad = await PostAsync(cook, path, body);
            await CustomerApi.AssertProblemAsync(bad, HttpStatusCode.BadRequest, "payment_invalid");
        }

        // Not a whole number: refused by the JSON reader before anything else.
        foreach (var raw in new[] { "1500.5", "1e3", "\"1000\"" })
        {
            using var content = new StringContent($$"""{"clientRequestId":"{{Guid.NewGuid()}}","amount":{{raw}},"method":"cash"}""", Encoding.UTF8, "application/json");
            using var fraction = await cook.PostAsync(path, content, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, fraction.StatusCode);
        }

        using var customerClient = fixture.CreateClient(customer.Token);
        Assert.Equal(25_000, (await CustomerApi.GetAsync<BalanceView>(Services, customerClient, "/api/customer/balance")).Debt);
        var card = await GetAsync<CustomerDebtDetail>(cook, $"/api/cook/customers/{customer.ProfileId}/debt");
        Assert.Equal((10_000L, PaymentMethod.Cash, "naqd"), (card.Payments.Single().Amount, card.Payments.Single().Method, card.Payments.Single().Note));
        Assert.Equal(25_000, card.UnpaidOrders.Single().Remaining);
    }

    [Fact]
    public async Task CreditLimit_SetValidatedAudited_AndUsedByTheNextOrder()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null, creditAllowed: true, creditBlock: true);
        var customer = await CustomerApi.CustomerAsync(Services, world, firstName: "Aziz");
        using var cook = CookClient(fixture, world.Cook);
        var path = $"/api/cook/customers/{customer.ProfileId}";

        foreach (var bad in new long[] { -1, 100_000_001 })
        {
            using var refused = await cook.PatchAsJsonAsync(path, new { creditLimit = bad }, Ct);
            await CustomerApi.AssertProblemAsync(refused, HttpStatusCode.BadRequest, "credit_limit_invalid");
        }

        using (var set = await cook.PatchAsJsonAsync(path, new { creditLimit = 20_000 }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
            Assert.Equal(20_000, (await CustomerApi.ReadAsync<CustomerDebtDetail>(Services, set)).CreditLimit);
        }

        using var customerClient = fixture.CreateClient(customer.Token);
        using (var order = await CustomerApi.PlaceAsync(customerClient, world.MenuId, CustomerApi.OrderBody(paymentMethod: "credit", lines: [(world.PlovItemId, 1)])))
        {
            await CustomerApi.AssertProblemAsync(order, HttpStatusCode.Conflict, "credit_limit_exceeded");
        }

        using (var unlimited = await cook.PatchAsJsonAsync(path, new { creditLimit = (long?)null }, Ct))
        {
            Assert.Null((await CustomerApi.ReadAsync<CustomerDebtDetail>(Services, unlimited)).CreditLimit);
        }

        var audit = await WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => entry.CookId == world.Cook.CookId && entry.Action == "credit_limit_changed").OrderBy(entry => entry.Id).ToListAsync(Ct));
        Assert.Equal(2, audit.Count);
        Assert.Equal(AuditActorType.Cook, audit[0].ActorType);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"credit_limit":null}"""), JsonNode.Parse(audit[0].Before!)), audit[0].Before);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"credit_limit":20000}"""), JsonNode.Parse(audit[0].After!)), audit[0].After);
    }

    [Fact]
    public async Task Settings_WeeklyDebtReminder_OffByDefault_Saved_UntouchedWhenNotSent()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var cook = CookClient(fixture, world.Cook);
        Assert.False((await GetAsync<CookSettingsResponse>(cook, "/api/cook/settings")).DebtRemindersEnabled);

        using (var on = await cook.PutAsJsonAsync("/api/cook/settings", new { workDays = new[] { 1, 2 }, language = "uz", debtRemindersEnabled = true }, Ct))
        {
            Assert.True((await CustomerApi.ReadAsync<CookSettingsResponse>(Services, on)).DebtRemindersEnabled);
        }

        using var other = await cook.PutAsJsonAsync("/api/cook/settings", new { workDays = new[] { 1 }, language = "uz" }, Ct);
        Assert.True((await CustomerApi.ReadAsync<CookSettingsResponse>(Services, other)).DebtRemindersEnabled);
    }

    /// <summary>
    /// Step 15 (D4): the card (and <c>GET /api/cook/customers/{id}</c>) says the customer turned the weekly reminder off,
    /// so the cook knows why none went.
    /// </summary>
    [Fact]
    public async Task Card_ShowsThatTheCustomerTurnedTheWeeklyReminderOff()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var customer = await CustomerApi.CustomerAsync(Services, world, firstName: "Dilnoza");
        using var cook = CookClient(fixture, world.Cook);
        string[] paths = [$"/api/cook/customers/{customer.ProfileId}/debt", $"/api/cook/customers/{customer.ProfileId}"];

        foreach (var path in paths)
        {
            Assert.True(await DebtRemindersAsync(cook, path), path);
        }

        using (var client = fixture.CreateClient(customer.Token))
        using (var off = await client.PatchAsJsonAsync("/api/customer/profile", new { debtRemindersEnabled = false }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        }

        foreach (var path in paths)
        {
            Assert.False(await DebtRemindersAsync(cook, path), path);
        }
    }

    [Fact]
    public async Task CustomerToken_OnTheNewRoutes_403()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        using var card = await client.GetAsync($"/api/cook/customers/{customer.ProfileId}/debt", Ct);
        using var pay = await PostAsync(client, $"/api/cook/customers/{customer.ProfileId}/payments", new { clientRequestId = Guid.NewGuid(), amount = 1, method = "cash" });

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (card.StatusCode, pay.StatusCode));
    }

    private async Task<T> GetAsync<T>(HttpClient client, string path) => await CustomerApi.GetAsync<T>(Services, client, path);

    /// <summary>The customer's weekly reminder switch as the cook's endpoint returns it (null: no such field).</summary>
    private static async Task<bool?> DebtRemindersAsync(HttpClient cook, string path)
    {
        using var response = await cook.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))?["debtRemindersEnabled"]?.GetValue<bool>();
    }

    private sealed record BalanceView(long Debt);
}
