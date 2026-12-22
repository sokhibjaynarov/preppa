using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Cooks;
using Preppa.Api.Tests.Customers;
using Preppa.Domain.Delivery;
using Preppa.Domain.Finance;
using Preppa.Domain.Orders;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Courier;

/// <summary>
/// Step 13, the cook's "Kuryer" screen API: links for chosen addresses of a closed menu (no overlap), their URL from
/// <c>Telegram:MiniAppUrl</c>, revoking, the reconciliation, and confirming or rejecting the courier's cash.
/// </summary>
public sealed class CookCourierEndpointsTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, IServiceProvider services)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(CourierWorld.Json(services), Ct))!;
    }

    private async Task<CookCourierLinkResponse> CreateAsync(HttpClient cook, CourierWorld world, string? name, params long[] addressIds)
    {
        using var response = await cook.PostAsJsonAsync($"/api/cook/menus/{world.World.MenuId}/courier-links", new { courierName = name, addressIds }, Ct);
        return await ReadAsync<CookCourierLinkResponse>(response, Services);
    }

    private async Task<CookCourierLinksResponse> ListAsync(HttpClient cook, CourierWorld world)
    {
        using var response = await cook.GetAsync($"/api/cook/menus/{world.World.MenuId}/courier-links", Ct);
        return await ReadAsync<CookCourierLinksResponse>(response, Services);
    }

    [Fact]
    public async Task Create_GivesTheLinkUrl_AndAddressesAreNotShared()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);

        var link = await CreateAsync(cook, world, " Jasur ", world.ItParkId, world.BoburHomeId);

        Assert.Equal(("Jasur", CourierLinkState.Active), (link.CourierName, link.State));
        Assert.Equal(new[] { world.ItParkId, world.BoburHomeId }.Order(), link.AddressIds);
        Assert.StartsWith(ApiFactory.MiniAppUrl + "c/", link.Url);
        var token = link.Url![(ApiFactory.MiniAppUrl.Length + 2)..];
        Assert.Equal(32, token.Length);
        using (var courier = CourierWorld.Client(fixture, token))
        {
            Assert.Equal(HttpStatusCode.OK, (await courier.GetAsync("/api/courier/page", Ct)).StatusCode);
        }

        foreach (var (body, status, code) in new (object Body, HttpStatusCode Status, string Code)[]
        {
            (new { addressIds = new[] { world.ItParkId, world.BankId } }, HttpStatusCode.Conflict, "address_already_assigned"),
            (new { addressIds = new[] { world.World.InactiveAddressId } }, HttpStatusCode.BadRequest, "unknown_address"),
            (new { addressIds = Array.Empty<long>() }, HttpStatusCode.BadRequest, "no_addresses"),
            (new { courierName = new string('x', 61), addressIds = new[] { world.BankId } }, HttpStatusCode.BadRequest, "invalid_courier_name"),
        })
        {
            using var refused = await cook.PostAsJsonAsync($"/api/cook/menus/{world.World.MenuId}/courier-links", body, Ct);
            await CustomerApi.AssertProblemAsync(refused, status, code);
        }

        var list = await ListAsync(cook, world);
        Assert.Equal(link.Id, Assert.Single(list.Links).Id);
        Assert.Equal(
            [(world.ItParkId, (long?)link.Id), (world.BankId, null), (world.BoburHomeId, link.Id)],
            list.Addresses.Select(address => (address.Id, address.LinkId)).OrderBy(row => row.Id));
    }

    [Fact]
    public async Task OpenMenu_HasNoCourierLink()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await OrderAsync(fixture, world, "Dilnoza");
        using var cook = CookClient(fixture, world.Cook);

        using var response = await cook.PostAsJsonAsync($"/api/cook/menus/{world.MenuId}/courier-links", new { addressIds = new[] { world.AddressId } }, Ct);

        await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "menu_not_closed");
    }

    /// <summary>Review: the customer card lists payments; a courier's pending cash is not one until the cook confirms it.</summary>
    [Fact]
    public async Task CustomerCard_DoesNotListPendingCourierCash_UntilConfirmed()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);
        var link = await CreateAsync(cook, world, "Jasur", world.ItParkId);
        using var courier = CourierWorld.Client(fixture, link.Url![(ApiFactory.MiniAppUrl.Length + 2)..]);
        using (var cash = await courier.PostAsJsonAsync("/api/courier/cash", new { orderId = world.DilnozaOrder, amount = 10_000, clientRequestId = Guid.NewGuid() }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, cash.StatusCode);
        }

        var profileId = world.Dilnoza.ProfileId!.Value;
        using (var card = await cook.GetAsync($"/api/cook/customers/{profileId}/debt", Ct))
        {
            Assert.Empty((await ReadAsync<CustomerDebtDetail>(card, Services)).Payments);
        }

        var paymentId = Assert.Single((await ListAsync(cook, world)).Links.Single().Payments).Id;
        using (var confirmed = await cook.PostAsJsonAsync($"/api/cook/courier-payments/{paymentId}/confirm", new { }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        }

        using var after = await cook.GetAsync($"/api/cook/customers/{profileId}/debt", Ct);
        var payment = Assert.Single((await ReadAsync<CustomerDebtDetail>(after, Services)).Payments);
        Assert.Equal((paymentId, 10_000L), (payment.Id, payment.Amount));
    }

    /// <summary>
    /// Review: a revoked link and the new one for the same address. What is still owed there belongs to one courier
    /// (the new one, or the one whose cash entry is waiting on it), so the links' "Olinishi kerak" add up to the
    /// address's cash once, not twice.
    /// </summary>
    [Fact]
    public async Task Reconciliation_CountsAnAddressOnce_AcrossARevokedLinkAndItsReplacement()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);
        var totals = await CourierWorld.WithDbAsync(Services, world.CookId, db => db.Orders.ToDictionaryAsync(order => order.Id, order => order.Total, Ct));
        var first = await CreateAsync(cook, world, "Jasur", world.ItParkId);
        using (var revoked = await cook.PostAsJsonAsync($"/api/cook/courier-links/{first.Id}/revoke", new { }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        }

        var second = await CreateAsync(cook, world, "Bekzod", world.ItParkId);

        var links = (await ListAsync(cook, world)).Links;
        var old = links.Single(link => link.Id == first.Id);
        var current = links.Single(link => link.Id == second.Id);
        Assert.Equal((0L, 0L, 0L), (old.Expected, old.Marked, old.Difference));
        Assert.Equal(totals[world.DilnozaOrder], current.Expected);
    }

    [Fact]
    public async Task Revoke_ClosesThePage_AndFreesTheAddresses()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);
        var link = await CreateAsync(cook, world, null, world.ItParkId);
        var token = link.Url![(ApiFactory.MiniAppUrl.Length + 2)..];

        using var revoked = await cook.PostAsJsonAsync($"/api/cook/courier-links/{link.Id}/revoke", new { }, Ct);
        var after = await ReadAsync<CookCourierLinkResponse>(revoked, Services);

        Assert.Equal((CourierLinkState.Revoked, (string?)null), (after.State, after.Url));
        using var courier = CourierWorld.Client(fixture, token);
        Assert.Equal(HttpStatusCode.NotFound, (await courier.GetAsync("/api/courier/page", Ct)).StatusCode);
        await CreateAsync(cook, world, null, world.ItParkId);
    }

    [Fact]
    public async Task Cash_Pending_Confirm_Reject_AndTheReconciliation()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);
        var link = await CreateAsync(cook, world, "Jasur", world.ItParkId, world.BoburHomeId);
        var token = link.Url![(ApiFactory.MiniAppUrl.Length + 2)..];
        var totals = await CourierWorld.WithDbAsync(Services, world.CookId, db => db.Orders.ToDictionaryAsync(order => order.Id, order => order.Total, Ct));
        var expected = totals[world.DilnozaOrder] + totals[world.BoburOrder];
        using var courier = CourierWorld.Client(fixture, token);
        foreach (var (orderId, amount) in new[] { (world.DilnozaOrder, totals[world.DilnozaOrder]), (world.BoburOrder, 20_000L) })
        {
            using var cash = await courier.PostAsJsonAsync("/api/courier/cash", new { orderId, amount, clientRequestId = Guid.NewGuid() }, Ct);
            Assert.Equal(HttpStatusCode.OK, cash.StatusCode);
        }

        var listed = Assert.Single((await ListAsync(cook, world)).Links);
        Assert.Equal((expected, totals[world.DilnozaOrder] + 20_000, totals[world.DilnozaOrder] + 20_000, 0L, expected - totals[world.DilnozaOrder] - 20_000),
            (listed.Expected, listed.Marked, listed.Pending, listed.Confirmed, listed.Difference));
        var dilnozaPayment = Assert.Single(listed.Payments, payment => payment.OrderId == world.DilnozaOrder);
        var boburPayment = Assert.Single(listed.Payments, payment => payment.OrderId == world.BoburOrder);
        Assert.Equal(("Dilnoza", PaymentStatus.Pending), (dilnozaPayment.CustomerName, dilnozaPayment.Status));

        // "Hammasi to'landi" with the courier's cash pending: confirm or reject first.
        using (var allPaid = await cook.PostAsJsonAsync($"/api/cook/menus/{world.World.MenuId}/addresses/{world.ItParkId}/cash-paid", new { }, Ct))
        {
            await CustomerApi.AssertProblemAsync(allPaid, HttpStatusCode.Conflict, "pending_courier_payments");
        }

        using (var confirmed = await cook.PostAsJsonAsync($"/api/cook/courier-payments/{dilnozaPayment.Id}/confirm", new { }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        }

        using (var rejectConfirmed = await cook.PostAsJsonAsync($"/api/cook/courier-payments/{dilnozaPayment.Id}/reject", new { }, Ct))
        {
            await CustomerApi.AssertProblemAsync(rejectConfirmed, HttpStatusCode.Conflict, "courier_payment_confirmed");
        }

        using (var rejected = await cook.PostAsJsonAsync($"/api/cook/courier-payments/{boburPayment.Id}/reject", new { }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        }

        var after = Assert.Single((await ListAsync(cook, world)).Links);
        Assert.Equal((expected, totals[world.DilnozaOrder], 0L, totals[world.DilnozaOrder]), (after.Expected, after.Marked, after.Pending, after.Confirmed));
        Assert.Equal(PaidStatus.Paid, await CourierWorld.WithDbAsync(Services, world.CookId, db => db.Orders.Where(order => order.Id == world.DilnozaOrder).Select(order => order.PaidStatus).SingleAsync(Ct)));
        Assert.DoesNotContain(after.Payments, payment => payment.Id == boburPayment.Id);
    }

    [Fact]
    public async Task Confirm_MoreThanStillOwed_IsRefused_ConfirmAll_ReportsEach()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);
        var link = await CreateAsync(cook, world, null, world.ItParkId, world.BoburHomeId);
        var token = link.Url![(ApiFactory.MiniAppUrl.Length + 2)..];
        var dilnozaTotal = await CourierWorld.WithDbAsync(Services, world.CookId, db => db.Orders.Where(order => order.Id == world.DilnozaOrder).Select(order => order.Total).SingleAsync(Ct));
        using var courier = CourierWorld.Client(fixture, token);
        foreach (var orderId in new[] { world.DilnozaOrder, world.BoburOrder })
        {
            using var cash = await courier.PostAsJsonAsync("/api/courier/cash", new { orderId, amount = 10_000, clientRequestId = Guid.NewGuid() }, Ct);
            Assert.Equal(HttpStatusCode.OK, cash.StatusCode);
        }

        // Meanwhile the cook records Dilnoza's payment by hand: only 5 000 is left on her order.
        using (var paid = await cook.PostAsJsonAsync($"/api/cook/customers/{world.Dilnoza.ProfileId}/payments", new
        {
            clientRequestId = Guid.NewGuid(), amount = dilnozaTotal - 5_000, method = "cash",
        }, Ct))
        {
            Assert.True(paid.IsSuccessStatusCode, await paid.Content.ReadAsStringAsync(Ct));
        }

        var payments = Assert.Single((await ListAsync(cook, world)).Links).Payments;
        var dilnoza = payments.Single(payment => payment.OrderId == world.DilnozaOrder);
        using (var refused = await cook.PostAsJsonAsync($"/api/cook/courier-payments/{dilnoza.Id}/confirm", new { }, Ct))
        {
            await CustomerApi.AssertProblemAsync(refused, HttpStatusCode.Conflict, "courier_payment_exceeds_debt");
            Assert.Contains("\"maxAmount\":5000", await refused.Content.ReadAsStringAsync(Ct));
        }

        using var all = await cook.PostAsJsonAsync($"/api/cook/courier-links/{link.Id}/payments/confirm-all", new { }, Ct);
        var results = await ReadAsync<CourierConfirmAllResponse>(all, Services);
        Assert.Equal(
            [(dilnoza.Id, "courier_payment_exceeds_debt"), (payments.Single(payment => payment.OrderId == world.BoburOrder).Id, (string?)null)],
            results.Results.Select(result => (result.PaymentId, result.Code)).OrderBy(row => row.Item2 is null));
    }

    [Fact]
    public async Task NoMiniAppUrl_IsAClearError()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        await using var factory = new ApiFactory(fixture.ConnectionString, new Dictionary<string, string?> { ["Telegram:MiniAppUrl"] = "" });
        using var cook = factory.CreateClient();
        cook.DefaultRequestHeaders.Authorization = new("Bearer", CustomerApi.CookToken(Services, world.World.Cook));

        using var response = await cook.PostAsJsonAsync($"/api/cook/menus/{world.World.MenuId}/courier-links", new { addressIds = new[] { world.ItParkId } }, Ct);

        await CustomerApi.AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "mini_app_not_configured");
        Assert.Equal(0, await CourierWorld.WithDbAsync(Services, world.CookId, db => db.CourierLinks.CountAsync(Ct)));
    }
}
