using System.Text.Json.Nodes;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Cooks;
using Preppa.Api.Tests.Customers;
using Preppa.Domain.Finance;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Cooks;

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
        Assert.Equal((35_000L, -35_000L), (byDebt[0].Debt, byDebt[0].LedgerBalance));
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

        // Another amount or method under the same id (the first answer was lost): what is recorded is named, nothing is added.
        foreach (var body in new object[]
                 {
                     new { clientRequestId = id, amount = 12_000, method = "cash" },
                     new { clientRequestId = id, amount = 10_000, method = "card" },
                 })
        {
            using var other = await PostAsync(cook, path, body);
            await CustomerApi.AssertProblemAsync(other, HttpStatusCode.Conflict, "payment_already_recorded");
            Assert.Equal(10_000, JsonNode.Parse(await other.Content.ReadAsStringAsync(Ct))!["amount"]!.GetValue<long>());
        }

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

    /// <summary>
    /// Credit is gone (owner, 2026-12-07): no credit limit or statement routes, no credit or weekly-reminder fields, and
    /// an order "on credit" is a bad request.
    /// </summary>
    [Fact]
    public async Task Credit_IsGone_NoRoutes_NoFields_NoPaymentMethod()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var customer = await CustomerApi.CustomerAsync(Services, world, firstName: "Aziz");
        using var cook = CookClient(fixture, world.Cook);
        using var customerClient = fixture.CreateClient(customer.Token);
        var path = $"/api/cook/customers/{customer.ProfileId}";

        using (var limit = await cook.PatchAsJsonAsync(path, new { creditLimit = 20_000 }, Ct))
        {
            Assert.Equal(HttpStatusCode.MethodNotAllowed, limit.StatusCode);
        }

        using (var statement = await cook.GetAsync($"{path}/statement", Ct))
        using (var send = await PostAsync(cook, $"{path}/statement", new { clientRequestId = Guid.NewGuid() }))
        {
            Assert.Equal(HttpStatusCode.NotFound, statement.StatusCode);
            Assert.True(send.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, send.StatusCode.ToString());
        }

        using (var order = await CustomerApi.PlaceAsync(customerClient, world.MenuId, CustomerApi.OrderBody(paymentMethod: "credit", lines: [(world.PlovItemId, 1)])))
        {
            Assert.Equal(HttpStatusCode.BadRequest, order.StatusCode);
        }

        string[] gone = ["creditAllowed", "creditBlock", "creditLimit", "openCreditOrders", "openOrders", "debtRemindersEnabled", "creditLimitExceeded"];
        foreach (var (client, read) in new[]
        {
            (cook, "/api/cook/settings"), (cook, path), (cook, $"{path}/debt"), (cook, "/api/cook/customers"),
            (customerClient, "/api/customer/me"), (customerClient, "/api/customer/balance"),
        })
        {
            using var response = await client.GetAsync(read, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.All(gone, field => Assert.DoesNotContain($"\"{field}\"", body, StringComparison.Ordinal));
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

    private sealed record BalanceView(long Debt);
}
