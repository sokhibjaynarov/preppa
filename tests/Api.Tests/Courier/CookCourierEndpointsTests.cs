using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Cooks;
using Preppa.Api.Tests.Customers;
using Preppa.Domain.Delivery;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;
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
    /// The same cash must not be recorded twice: until the cook decides, the card says how much couriers took from this
    /// customer and on which menus it is confirmed. A payment by hand is still taken next to it (SPEC "Kuryer" → "Naqd").
    /// </summary>
    [Fact]
    public async Task CustomerCard_TellsTheCourierCashThatWaits_AndOnWhichMenus()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);
        var link = await CreateAsync(cook, world, "Jasur", world.ItParkId, world.BankId);
        using var courier = CourierWorld.Client(fixture, TokenOf(link));
        var (today, yesterday) = await CourierWorld.WithDbAsync(Services, world.CookId, async db =>
        {
            var menu = await db.DailyMenus.SingleAsync(row => row.Id == world.World.MenuId, Ct);
            return ((menu.Id, menu.Date), await YesterdayWithCashAsync(db, world, link.Id, menu.Date.AddDays(-1), 7_000));
        });
        var older = new PendingCourierMenuView(yesterday.Id, yesterday.Date, 7_000);
        var newer = new PendingCourierMenuView(today.Id, today.Date, 10_000);
        await AssertWaitingAsync(cook, world, older);

        var paymentId = await EnterCashAsync(cook, courier, world, world.DilnozaOrder, 10_000);
        await EnterCashAsync(cook, courier, world, world.KamolaOrder, 5_000); // another customer's
        await AssertWaitingAsync(cook, world, older, newer);

        // Told, never refused; what the cook records by hand is another payment.
        using (var byHand = await cook.PostAsJsonAsync(
            $"/api/cook/customers/{world.Dilnoza.ProfileId}/payments", new { clientRequestId = Guid.NewGuid(), amount = 1_000, method = "cash" }, Ct))
        {
            Assert.Equal(HttpStatusCode.Created, byHand.StatusCode);
        }

        await AssertWaitingAsync(cook, world, older, newer);
        using (var confirmed = await ConfirmAsync(cook, paymentId, 10_000))
        {
            Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        }

        await AssertWaitingAsync(cook, world, older);
        var rejected = await CourierWorld.WithDbAsync(Services, world.CookId, db =>
            db.Payments.Where(payment => payment.CookCustomerId == world.Dilnoza.ProfileId && payment.Status == PaymentStatus.Pending).Select(payment => payment.Id).SingleAsync(Ct));
        using (var response = await cook.PostAsJsonAsync($"/api/cook/courier-payments/{rejected}/reject", new { }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await AssertWaitingAsync(cook, world);
    }

    private async Task AssertWaitingAsync(HttpClient cook, CourierWorld world, params PendingCourierMenuView[] expected)
    {
        using var response = await cook.GetAsync($"/api/cook/customers/{world.Dilnoza.ProfileId}/debt", Ct);
        var card = await ReadAsync<CustomerDebtDetail>(response, Services);
        Assert.Equal(expected, card.PendingCourierMenus);
        Assert.Equal(expected.Sum(menu => menu.Amount), card.PendingCourierCash);
    }

    /// <summary>The day before, closed too: an order of Dilnoza's with cash the courier entered and nobody decided on.</summary>
    private static async Task<(long Id, DateOnly Date)> YesterdayWithCashAsync(PreppaDbContext db, CourierWorld world, long linkId, DateOnly date, long cash)
    {
        var menu = new DailyMenu { CookId = world.CookId, Date = date, DeadlineAt = DateTimeOffset.UtcNow.AddDays(-1), Status = MenuStatus.Closed };
        db.DailyMenus.Add(menu);
        await db.SaveChangesAsync(Ct);
        var order = new Order
        {
            CookId = world.CookId, MenuId = menu.Id, CookCustomerId = world.Dilnoza.ProfileId!.Value, CreatedBy = world.Dilnoza.UserId, AddressId = world.ItParkId,
            Subtotal = 30_000, Total = 30_000, PaymentMethod = OrderPaymentMethod.Cash, Status = OrderStatus.Preparing, ClientRequestId = Guid.NewGuid(),
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync(Ct);
        db.Payments.Add(new Payment
        {
            CookId = world.CookId, CookCustomerId = order.CookCustomerId, Amount = cash, Method = PaymentMethod.Cash,
            Status = PaymentStatus.Pending, CourierLinkId = linkId, OrderId = order.Id,
        });
        await db.SaveChangesAsync(Ct);
        return (menu.Id, menu.Date);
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

    /// <summary>The courier corrected the sum while the cook looked at the old one: the old one is never confirmed.</summary>
    [Fact]
    public async Task Confirm_TakesTheAmountTheCookSaw_AndRefusesAnotherOne()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);
        var link = await CreateAsync(cook, world, null, world.ItParkId);
        using var courier = CourierWorld.Client(fixture, TokenOf(link));
        var paymentId = await EnterCashAsync(cook, courier, world, world.DilnozaOrder, 10_000);
        await EnterCashAsync(cook, courier, world, world.DilnozaOrder, 25_000);

        using (var stale = await ConfirmAsync(cook, paymentId, 10_000))
        {
            await AssertAmountChangedAsync(stale, 25_000);
        }

        Assert.Equal((PaymentStatus.Pending, 0L), await PaymentAsync(world, paymentId));
        using (var current = await ConfirmAsync(cook, paymentId, 25_000))
        {
            Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        }

        // Asked again after a lost answer it is done already; the old amount is still not what was written.
        using (var again = await ConfirmAsync(cook, paymentId, 25_000))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        using (var stale = await ConfirmAsync(cook, paymentId, 10_000))
        {
            await AssertAmountChangedAsync(stale, 25_000);
        }

        Assert.Equal((PaymentStatus.Confirmed, 25_000L), await PaymentAsync(world, paymentId));
    }

    /// <summary>The courier's correction is still being written when the cook confirms: the confirm waits and sees it.</summary>
    [Fact]
    public async Task Confirm_WhileTheCourierCorrectsTheSum_IsComparedWithTheNewOne()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);
        var link = await CreateAsync(cook, world, null, world.ItParkId);
        using var courier = CourierWorld.Client(fixture, TokenOf(link));
        var paymentId = await EnterCashAsync(cook, courier, world, world.DilnozaOrder, 10_000);
        foreach (var confirm in new Func<Task<HttpResponseMessage>>[]
        {
            () => ConfirmAsync(cook, paymentId, 10_000),
            () => ConfirmAllAsync(cook, link.Id, (paymentId, 10_000)),
        })
        {
            await using var correction = await HeldTransaction.BeginAsync(Services, db => db.Payments.IgnoreQueryFilters()
                .Where(payment => payment.Id == paymentId).ExecuteUpdateAsync(set => set.SetProperty(payment => payment.Amount, 25_000), Ct));
            var request = confirm();
            await correction.WaitUntilBlockingAsync(request);
            await correction.CommitAsync();

            using var refused = await request;
            await AssertAmountChangedAsync(refused, 25_000);
            Assert.Equal((PaymentStatus.Pending, 0L), await PaymentAsync(world, paymentId));
            await EnterCashAsync(cook, courier, world, world.DilnozaOrder, 10_000);
        }
    }

    /// <summary>"Hammasini tasdiqlash" confirms what the cook saw, together or not at all; what came in meanwhile waits.</summary>
    [Fact]
    public async Task ConfirmAll_WithTheList_ConfirmsExactlyThat_AllOrNone()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);
        var link = await CreateAsync(cook, world, null, world.ItParkId, world.BankId, world.BoburHomeId);
        using var courier = CourierWorld.Client(fixture, TokenOf(link));
        var dilnoza = await EnterCashAsync(cook, courier, world, world.DilnozaOrder, 10_000);
        var bobur = await EnterCashAsync(cook, courier, world, world.BoburOrder, 20_000);
        var late = await EnterCashAsync(cook, courier, world, world.KamolaOrder, 5_000);

        // One of them is no longer the sum the cook saw: none is confirmed.
        await EnterCashAsync(cook, courier, world, world.BoburOrder, 21_000);
        using (var stale = await ConfirmAllAsync(cook, link.Id, (dilnoza, 10_000), (bobur, 20_000)))
        {
            await AssertAmountChangedAsync(stale, 21_000, bobur);
        }

        Assert.Equal((PaymentStatus.Pending, 0L), await PaymentAsync(world, dilnoza));

        using (var confirmed = await ConfirmAllAsync(cook, link.Id, (dilnoza, 10_000), (bobur, 21_000)))
        {
            var results = (await ReadAsync<CourierConfirmAllResponse>(confirmed, Services)).Results;
            Assert.Equal([(dilnoza, (string?)null), (bobur, null)], results.Select(result => (result.PaymentId, result.Code)).OrderBy(row => row.PaymentId));
        }

        Assert.Equal((PaymentStatus.Confirmed, 10_000L), await PaymentAsync(world, dilnoza));
        Assert.Equal((PaymentStatus.Confirmed, 21_000L), await PaymentAsync(world, bobur));
        Assert.Equal((PaymentStatus.Pending, 0L), await PaymentAsync(world, late));

        // The answer was lost and the app asks again: the same list is done already, nothing is written twice.
        using (var again = await ConfirmAllAsync(cook, link.Id, (dilnoza, 10_000), (bobur, 21_000)))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        Assert.Equal((PaymentStatus.Confirmed, 10_000L), await PaymentAsync(world, dilnoza));

        // An empty list is nothing to confirm, not "everything".
        using (var none = await ConfirmAllAsync(cook, link.Id))
        {
            Assert.Empty((await ReadAsync<CourierConfirmAllResponse>(none, Services)).Results);
        }

        Assert.Equal((PaymentStatus.Pending, 0L), await PaymentAsync(world, late));
    }

    [Fact]
    public async Task ConfirmAll_WithAPaymentThatIsGone_OrIsNotOfThisLink_ConfirmsNone()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var foreign = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);
        using var otherCook = CookClient(fixture, foreign.World.Cook);
        var link = await CreateAsync(cook, world, null, world.ItParkId, world.BoburHomeId);
        var bank = await CreateAsync(cook, world, null, world.BankId);
        var foreignLink = await CreateAsync(otherCook, foreign, null, foreign.ItParkId);
        using var courier = CourierWorld.Client(fixture, TokenOf(link));
        using var bankCourier = CourierWorld.Client(fixture, TokenOf(bank));
        using var foreignCourier = CourierWorld.Client(fixture, TokenOf(foreignLink));
        var dilnoza = await EnterCashAsync(cook, courier, world, world.DilnozaOrder, 10_000);
        var rejected = await EnterCashAsync(cook, courier, world, world.BoburOrder, 20_000);
        using (var reject = await cook.PostAsJsonAsync($"/api/cook/courier-payments/{rejected}/reject", new { }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, reject.StatusCode);
        }

        var ofAnotherLink = await EnterCashAsync(cook, bankCourier, world, world.KamolaOrder, 5_000);
        var ofAnotherCook = await EnterCashAsync(otherCook, foreignCourier, foreign, foreign.DilnozaOrder, 5_000);

        foreach (var (id, amount) in new[] { (rejected, 20_000L), (ofAnotherLink, 5_000L), (ofAnotherCook, 5_000L) })
        {
            using var refused = await ConfirmAllAsync(cook, link.Id, (dilnoza, 10_000), (id, amount));
            await AssertAmountChangedAsync(refused, null, id);
        }

        Assert.Equal((PaymentStatus.Pending, 0L), await PaymentAsync(world, dilnoza));
        Assert.Equal((PaymentStatus.Pending, 0L), await PaymentAsync(world, ofAnotherLink));
        Assert.Equal((PaymentStatus.Pending, 0L), await PaymentAsync(foreign, ofAnotherCook));
    }

    [Fact]
    public async Task ConfirmAll_WithTheList_OnePaymentOverTheDebt_ConfirmsNone()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);
        var link = await CreateAsync(cook, world, null, world.ItParkId, world.BoburHomeId);
        using var courier = CourierWorld.Client(fixture, TokenOf(link));
        var dilnoza = await EnterCashAsync(cook, courier, world, world.DilnozaOrder, 10_000);
        var bobur = await EnterCashAsync(cook, courier, world, world.BoburOrder, 20_000);
        var boburTotal = await CourierWorld.WithDbAsync(Services, world.CookId, db => db.Orders.Where(order => order.Id == world.BoburOrder).Select(order => order.Total).SingleAsync(Ct));
        using (var paid = await cook.PostAsJsonAsync(
            $"/api/cook/customers/{world.Bobur.ProfileId}/payments", new { clientRequestId = Guid.NewGuid(), amount = boburTotal - 5_000, method = "cash" }, Ct))
        {
            Assert.True(paid.IsSuccessStatusCode, await paid.Content.ReadAsStringAsync(Ct));
        }

        using var refused = await ConfirmAllAsync(cook, link.Id, (dilnoza, 10_000), (bobur, 20_000));

        await CustomerApi.AssertProblemAsync(refused, HttpStatusCode.Conflict, "courier_payment_exceeds_debt");
        var body = await refused.Content.ReadAsStringAsync(Ct);
        Assert.Contains("\"maxAmount\":5000", body, StringComparison.Ordinal);
        Assert.Contains($"\"paymentId\":{bobur}", body, StringComparison.Ordinal);
        Assert.Equal((PaymentStatus.Pending, 0L), await PaymentAsync(world, dilnoza));
    }

    /// <summary>Two devices of the cook at once: each payment is written once, whoever comes first.</summary>
    [Fact]
    public async Task ConfirmAll_InParallelWithItselfAndASingleConfirm_WritesEachPaymentOnce()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);
        var link = await CreateAsync(cook, world, null, world.ItParkId, world.BankId, world.BoburHomeId);
        using var courier = CourierWorld.Client(fixture, TokenOf(link));
        var dilnoza = await EnterCashAsync(cook, courier, world, world.DilnozaOrder, 10_000);
        var bobur = await EnterCashAsync(cook, courier, world, world.BoburOrder, 20_000);
        var kamola = await EnterCashAsync(cook, courier, world, world.KamolaOrder, 5_000);
        (long, long)[] all = [(kamola, 5_000), (dilnoza, 10_000), (bobur, 20_000)];

        var calls = new List<Task<HttpResponseMessage>>();
        for (var i = 0; i < 3; i++)
        {
            calls.Add(ConfirmAllAsync(cook, link.Id, all));
            calls.Add(ConfirmAllAsync(cook, link.Id, [.. all.Reverse()]));
            calls.Add(ConfirmAsync(cook, bobur, 20_000));
        }

        foreach (var response in await Task.WhenAll(calls))
        {
            using (response)
            {
                Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
            }
        }

        foreach (var (id, amount) in all)
        {
            Assert.Equal((PaymentStatus.Confirmed, amount), await PaymentAsync(world, id));
        }
    }

    private static string TokenOf(CookCourierLinkResponse link) => link.Url![(ApiFactory.MiniAppUrl.Length + 2)..];

    /// <summary>The courier enters (or corrects) an order's cash; returns the payment's id as the cook's screen has it.</summary>
    private async Task<long> EnterCashAsync(HttpClient cook, HttpClient courier, CourierWorld world, long orderId, long amount)
    {
        using var cash = await courier.PostAsJsonAsync("/api/courier/cash", new { orderId, amount, clientRequestId = Guid.NewGuid() }, Ct);
        Assert.True(cash.IsSuccessStatusCode, await cash.Content.ReadAsStringAsync(Ct));
        var payment = Assert.Single(
            (await ListAsync(cook, world)).Links.SelectMany(link => link.Payments), payment => payment.OrderId == orderId && payment.Status == PaymentStatus.Pending);
        Assert.Equal(amount, payment.Amount);
        return payment.Id;
    }

    private static Task<HttpResponseMessage> ConfirmAsync(HttpClient cook, long paymentId, long amount) =>
        cook.PostAsJsonAsync($"/api/cook/courier-payments/{paymentId}/confirm", new { amount }, Ct);

    private static Task<HttpResponseMessage> ConfirmAllAsync(HttpClient cook, long linkId, params (long Id, long Amount)[] payments) =>
        cook.PostAsJsonAsync(
            $"/api/cook/courier-links/{linkId}/payments/confirm-all", new { payments = payments.Select(payment => new { id = payment.Id, amount = payment.Amount }) }, Ct);

    /// <summary>A payment's status and what the ledger holds for it.</summary>
    private Task<(PaymentStatus Status, long Ledger)> PaymentAsync(CourierWorld world, long paymentId) =>
        CourierWorld.WithDbAsync(Services, world.CookId, async db => (
            await db.Payments.Where(payment => payment.Id == paymentId).Select(payment => payment.Status).SingleAsync(Ct),
            await db.LedgerEntries.Where(entry => entry.PaymentId == paymentId).SumAsync(entry => entry.Amount, Ct)));

    private static async Task AssertAmountChangedAsync(HttpResponseMessage response, long? amount, long? paymentId = null)
    {
        await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "amount_changed");
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains($"\"amount\":{amount?.ToString(CultureInfo.InvariantCulture) ?? "null"}", body, StringComparison.Ordinal);
        if (paymentId is { } id)
        {
            Assert.Contains($"\"paymentId\":{id}", body, StringComparison.Ordinal);
        }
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
