using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Courier;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Courier;

/// <summary>
/// Step 13 courier actions over HTTP (SPEC "Kuryer" 4–6): "Yo'lga chiqdim", "Yetkazildi" for an order or a whole stop,
/// and the cash taken, each answering with the fresh page. Ids outside the link are 404 <c>not_found</c>.
/// </summary>
public sealed class CourierActionTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private Task<Dictionary<long, OrderStatus>> StatusesAsync(CourierWorld world) =>
        CourierWorld.WithDbAsync(Services, world.CookId, db => db.Orders.Where(order => order.MenuId == world.World.MenuId)
            .ToDictionaryAsync(order => order.Id, order => order.Status, Ct));

    private async Task<CourierPageResponse> PostAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<CourierPageResponse>(CourierWorld.Json(Services), Ct))!;
    }

    [Fact]
    public async Task Depart_ThenDeliver_OrderAndStop()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (_, token) = await world.LinkAsync(Services, world.ItParkId, world.BoburHomeId);
        using var client = CourierWorld.Client(fixture, token);

        var departed = await PostAsync(client, "/api/courier/depart", new { });
        Assert.True(departed.Started);
        var statuses = await StatusesAsync(world);
        Assert.Equal(
            (OrderStatus.OnTheWay, OrderStatus.OnTheWay, OrderStatus.OnTheWay, OrderStatus.Preparing),
            (statuses[world.DilnozaOrder], statuses[world.SardorOrder], statuses[world.BoburOrder], statuses[world.KamolaOrder]));

        var one = await PostAsync(client, "/api/courier/deliver", new { orderIds = new[] { world.DilnozaOrder } });
        Assert.Equal(OrderStatus.Delivered, one.Stops[0].Orders.Single(order => order.Id == world.DilnozaOrder).Status);
        await PostAsync(client, "/api/courier/deliver", new { addressId = world.BoburHomeId });
        statuses = await StatusesAsync(world);
        Assert.Equal(
            (OrderStatus.Delivered, OrderStatus.OnTheWay, OrderStatus.Delivered, OrderStatus.Preparing),
            (statuses[world.DilnozaOrder], statuses[world.SardorOrder], statuses[world.BoburOrder], statuses[world.KamolaOrder]));

        // Outside the link: the other stop and its order, by address or by order id.
        foreach (var body in new object[] { new { addressId = world.BankId }, new { orderIds = new[] { world.KamolaOrder } }, new { orderIds = Array.Empty<long>() } })
        {
            using var response = await client.PostAsJsonAsync("/api/courier/deliver", body, Ct);
            await CustomerApi.AssertProblemAsync(response, HttpStatusCode.NotFound, "not_found");
        }

        Assert.Equal(OrderStatus.Preparing, (await StatusesAsync(world))[world.KamolaOrder]);
    }

    [Fact]
    public async Task Cash_IsPending_OneRowPerRequestId_AndShownAsMarked()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (linkId, token) = await world.LinkAsync(Services, world.ItParkId);
        using var client = CourierWorld.Client(fixture, token);
        var requestId = Guid.NewGuid();

        var first = await PostAsync(client, "/api/courier/cash", new { orderId = world.DilnozaOrder, amount = 10_000, clientRequestId = requestId });
        var again = await PostAsync(client, "/api/courier/cash", new { orderId = world.DilnozaOrder, amount = 10_000, clientRequestId = requestId });

        Assert.Equal(10_000, first.Stops[0].Orders.Single(order => order.Id == world.DilnozaOrder).Marked);
        Assert.Equal(10_000, again.Stops[0].Orders.Single(order => order.Id == world.DilnozaOrder).Marked);
        var payments = await CourierWorld.WithDbAsync(Services, world.CookId, db => db.Payments.Where(payment => payment.CourierLinkId == linkId).ToListAsync(Ct));
        var payment = Assert.Single(payments);
        Assert.Equal((PaymentStatus.Pending, 10_000L, (long?)world.DilnozaOrder), (payment.Status, payment.Amount, payment.OrderId));
        Assert.Equal(0, await CourierWorld.WithDbAsync(Services, world.CookId, db => db.LedgerEntries.CountAsync(entry => entry.PaymentId == payment.Id, Ct)));
    }

    /// <summary>
    /// 2026-12-08: once the courier has taken all the cash still owed on an order, the customer sees it paid and owes
    /// nothing; the cook still sees the debt until confirming. A part leaves the order unpaid, the rest owed.
    /// </summary>
    [Fact]
    public async Task Cash_CountsAsPaidForTheCustomer_TheCookStillConfirms()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (_, token) = await world.LinkAsync(Services, world.ItParkId);
        using var courier = CourierWorld.Client(fixture, token);
        using var customer = fixture.CreateClient(world.Dilnoza.Token);
        var total = await CourierWorld.WithDbAsync(Services, world.CookId, db => db.Orders.Where(order => order.Id == world.DilnozaOrder).Select(order => order.Total).SingleAsync(Ct));

        await PostAsync(courier, "/api/courier/cash", new { orderId = world.DilnozaOrder, amount = 10_000, clientRequestId = Guid.NewGuid() });
        Assert.Equal((PaidStatus.Unpaid, total - 10_000), await CustomerViewAsync(customer, world.DilnozaOrder));

        await PostAsync(courier, "/api/courier/cash", new { orderId = world.DilnozaOrder, amount = total, clientRequestId = Guid.NewGuid() });
        Assert.Equal((PaidStatus.Paid, 0L), await CustomerViewAsync(customer, world.DilnozaOrder));

        using var cook = CookClient(fixture, world.World.Cook);
        var card = await CustomerApi.GetAsync<Oshpazim.Api.Cooks.CustomerDebtDetail>(Services, cook, $"/api/cook/customers/{world.Dilnoza.ProfileId}/debt");
        Assert.Equal(total, card.Debt);
    }

    private async Task<(PaidStatus Order, long Balance)> CustomerViewAsync(HttpClient customer, long orderId)
    {
        var order = await CustomerApi.GetAsync<Oshpazim.Api.Customers.CustomerOrderResponse>(Services, customer, $"/api/customer/orders/{orderId}");
        var balance = await CustomerApi.GetAsync<Oshpazim.Api.Customers.CustomerBalanceResponse>(Services, customer, "/api/customer/balance");
        return (order.PaidStatus, balance.Debt);
    }

    [Theory]
    [InlineData("card", 1_000, HttpStatusCode.Conflict, "courier_not_cash")]
    [InlineData("cash", 0, HttpStatusCode.BadRequest, "invalid_amount")]
    [InlineData("cash", 10_000_000, HttpStatusCode.Conflict, "courier_cash_exceeds_remaining")]
    [InlineData("other", 1_000, HttpStatusCode.NotFound, "not_found")]
    public async Task Cash_Refusals(string target, long amount, HttpStatusCode status, string code)
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (_, token) = await world.LinkAsync(Services, world.ItParkId);
        using var client = CourierWorld.Client(fixture, token);
        var orderId = target switch { "card" => world.SardorOrder, "other" => world.KamolaOrder, _ => world.DilnozaOrder };

        using var response = await client.PostAsJsonAsync("/api/courier/cash", new { orderId, amount, clientRequestId = Guid.NewGuid() }, Ct);

        await CustomerApi.AssertProblemAsync(response, status, code);
        Assert.Equal(0, await CourierWorld.WithDbAsync(Services, world.CookId, db => db.Payments.CountAsync(payment => payment.CourierLinkId != null, Ct)));
    }
}
