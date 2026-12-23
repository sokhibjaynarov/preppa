using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Api.Customers;
using Preppa.Api.Telegram;
using Preppa.Api.Tests.Seed;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Tests.Customers;

/// <summary>
/// The customer's own orders through the Mini App API (SPEC "Mijoz Mini App'i", acceptance "Mijoz"): server deadline,
/// one atomic portion UPDATE per line, idempotent <c>client_request_id</c>, one live order per menu, credit limit with
/// open credit orders, rate limit.
/// </summary>
public sealed class CustomerOrderTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CustomerApi.Ct;

    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task Place_UsesProfileAddress_AndTheCooksBotConfirmsToTheCustomer()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world, canMessage: true);
        using var client = fixture.CreateClient(customer.Token);

        using var response = await CustomerApi.PlaceAsync(
            client, world.MenuId, CustomerApi.OrderBody(comment: "piyozsiz", lines: [(world.PlovItemId, 2), (world.SaladItemId, 1)]));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var placed = await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, response);
        var order = placed.Order;
        Assert.Equal(
            (world.AddressId, "IT Park", 72_000L, 5_000L, 77_000L, OrderStatus.Accepted, true, "piyozsiz"),
            (order.AddressId, order.AddressName, order.Subtotal, order.DeliveryFee, order.Total, order.Status, order.Editable, order.Comment));
        Assert.Equal([("Plov", 2), ("Salat", 1)], order.Items.Select(item => (item.Name, item.Qty)));
        Assert.Equal(2, await CustomerApi.SoldAsync(Services, world.PlovItemId));

        var message = Assert.Single(await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId));
        Assert.Equal(
            "Buyurtmangiz qabul qilindi: Plov × 2, Salat × 1. Jami: 77 000 so'm. Manzil: IT Park. Deadline'gacha uni Mini App'da o'zgartirishingiz yoki bekor qilishingiz mumkin.",
            message.Field("text"));
        Assert.Contains("p=orders", message.Json("reply_markup")!["inline_keyboard"]![0]![0]!["web_app"]!["url"]!.GetValue<string>());

        var menu = await CustomerApi.GetAsync<CustomerMenuResponse>(Services, client, $"/api/customer/menus/{world.MenuId}");
        Assert.Equal(order.Id, menu.MyOrderId);
        Assert.Equal(3, menu.Items.Single(item => item.Id == world.PlovItemId).Remaining);
    }

    [Fact]
    public async Task Place_CustomerTheBotMayNotMessage_GetsNoMessage()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world, canMessage: false);
        using var client = fixture.CreateClient(customer.Token);

        using var response = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Empty(await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId));
    }

    /// <summary>SPEC acceptance: an order sent one second after the deadline is refused (the server's clock decides).</summary>
    [Fact]
    public async Task Place_OneSecondAfterTheDeadline_IsRefused_OneSecondBefore_IsAccepted()
    {
        var deadline = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds());
        var clock = new ManualTimeProvider(deadline.AddSeconds(1));
        await using var factory = new ApiFactory(fixture.ConnectionString, null, builder => builder.ConfigureTestServices(
            services => services.AddSingleton<TimeProvider>(clock)));
        var world = await CustomerApi.SeedWorldAsync(factory.Services, deadline: deadline);
        var late = await CustomerApi.CustomerAsync(factory.Services, world);
        var early = await CustomerApi.CustomerAsync(factory.Services, world);

        // Tokens from the shared host: its real clock issues them, so the JWT is valid while the API's clock is moved.
        using var lateClient = factory.CreateClient();
        lateClient.DefaultRequestHeaders.Authorization = new("Bearer", CustomerApi.Token(Services, world.Cook, late.UserId, late.TelegramId));
        using var refused = await CustomerApi.PlaceAsync(lateClient, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));
        var menu = await CustomerApi.GetAsync<CustomerMenuResponse>(factory.Services, lateClient, $"/api/customer/menus/{world.MenuId}");

        clock.UtcNow = deadline.AddSeconds(-1);
        using var earlyClient = factory.CreateClient();
        earlyClient.DefaultRequestHeaders.Authorization = new("Bearer", CustomerApi.Token(Services, world.Cook, early.UserId, early.TelegramId));
        using var accepted = await CustomerApi.PlaceAsync(earlyClient, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));

        await CustomerApi.AssertProblemAsync(refused, HttpStatusCode.Conflict, "deadline_passed");
        Assert.False(menu.AcceptingOrders);
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        Assert.Equal(1, await CustomerApi.SoldAsync(factory.Services, world.PlovItemId));
    }

    /// <summary>SPEC acceptance: a limit of 5 portions and 6 customers ordering at once: 5 pass, 1 is told "tugadi".</summary>
    [Fact]
    public async Task SixCustomersAtOnce_LimitFive_FivePass_OneIsSoldOut()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 5);
        var customers = new List<SeededCustomer>();
        for (var i = 0; i < 6; i++)
        {
            customers.Add(await CustomerApi.CustomerAsync(Services, world));
        }

        var clients = customers.Select(customer => fixture.CreateClient(customer.Token)).ToList();
        try
        {
            using var start = new ManualResetEventSlim();
            var requests = clients.Select(client => Task.Run(
                () =>
                {
                    start.Wait(Ct);
                    return CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));
                },
                Ct)).ToList();
            start.Set(); // all six are queued: release them together
            var responses = await Task.WhenAll(requests);

            Assert.Equal(5, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
            var soldOut = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
            await CustomerApi.AssertProblemAsync(soldOut, HttpStatusCode.Conflict, "sold_out");
            Assert.Equal(5, await CustomerApi.SoldAsync(Services, world.PlovItemId));
            Assert.Equal(5, await LiveOrdersAsync(world.MenuId));

            var menu = await CustomerApi.GetAsync<CustomerMenuResponse>(Services, clients[0], $"/api/customer/menus/{world.MenuId}");
            var plov = menu.Items.Single(item => item.Id == world.PlovItemId);
            Assert.Equal((0, true), (plov.Remaining, plov.SoldOut));
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
        finally
        {
            clients.ForEach(client => client.Dispose());
        }
    }

    /// <summary>SPEC acceptance: the same <c>client_request_id</c> sent twice creates one order.</summary>
    [Fact]
    public async Task SameClientRequestIdTwice_CreatesOneOrder()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        var requestId = Guid.NewGuid();

        using var first = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(requestId, lines: [(world.PlovItemId, 2)]));
        using var second = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(requestId, lines: [(world.PlovItemId, 2)]));

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (first.StatusCode, second.StatusCode));
        Assert.Equal(
            (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, first)).Order.Id,
            (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, second)).Order.Id);
        Assert.Equal(1, await LiveOrdersAsync(world.MenuId));
        Assert.Equal(2, await CustomerApi.SoldAsync(Services, world.PlovItemId));
    }

    /// <summary>
    /// The answer to the first try was lost, the cart changed, and it was sent again under the same id: the customer is
    /// shown the order that exists instead of hearing that this cart was ordered.
    /// </summary>
    [Fact]
    public async Task SameClientRequestIdWithAnotherCart_Returns409WithTheStoredOrder()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        var requestId = Guid.NewGuid();
        using var first = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(requestId, lines: [(world.PlovItemId, 2)]));
        var existing = (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, first)).Order.Id;

        using var second = await CustomerApi.PlaceAsync(
            client, world.MenuId, CustomerApi.OrderBody(requestId, lines: [(world.PlovItemId, 2), (world.SaladItemId, 1)]));

        await CustomerApi.AssertProblemAsync(second, HttpStatusCode.Conflict, "already_ordered");
        Assert.Equal(existing, System.Text.Json.Nodes.JsonNode.Parse(await second.Content.ReadAsStringAsync(Ct))!["existingOrderId"]!.GetValue<long>());
        Assert.Equal(1, await LiveOrdersAsync(world.MenuId));
        Assert.Equal((2, 0), (await CustomerApi.SoldAsync(Services, world.PlovItemId), await CustomerApi.SoldAsync(Services, world.SaladItemId)));
    }

    /// <summary>A double tap that sends the same request in parallel still creates one order and takes portions once.</summary>
    [Fact]
    public async Task SameClientRequestIdInParallel_CreatesOneOrder()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 50);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        var requestId = Guid.NewGuid();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(requestId, lines: [(world.PlovItemId, 3)]))));

        Assert.All(responses, response => Assert.True(response.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, response.StatusCode.ToString()));
        var ids = new HashSet<long>();
        foreach (var response in responses)
        {
            ids.Add((await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, response)).Order.Id);
            response.Dispose();
        }

        Assert.Single(ids);
        Assert.Equal(1, await LiveOrdersAsync(world.MenuId));
        Assert.Equal(3, await CustomerApi.SoldAsync(Services, world.PlovItemId));
    }

    [Fact]
    public async Task SecondOrderWithAnotherRequestId_Returns409WithTheExistingOrder()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        using var first = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));
        var existing = (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, first)).Order.Id;

        using var second = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.SaladItemId, 1)]));

        await CustomerApi.AssertProblemAsync(second, HttpStatusCode.Conflict, "already_ordered");
        var body = System.Text.Json.Nodes.JsonNode.Parse(await second.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal(existing, body["existingOrderId"]!.GetValue<long>());
        Assert.Equal(0, await CustomerApi.SoldAsync(Services, world.SaladItemId));
    }

    [Fact]
    public async Task Change_MovesPortionsByTheDifference_Cancel_ReleasesThem()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 5);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        using var placedResponse = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 2)]));
        var orderId = (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, placedResponse)).Order.Id;

        using var changed = await client.PutAsJsonAsync($"/api/customer/orders/{orderId}", new
        {
            items = new[] { new { menuItemId = world.PlovItemId, qty = 4 }, new { menuItemId = world.SaladItemId, qty = 1 } },
            paymentMethod = "card",
            comment = "achchiq emas",
        }, Ct);
        var afterChange = await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, changed);
        using var tooMany = await client.PutAsJsonAsync($"/api/customer/orders/{orderId}", new
        {
            items = new[] { new { menuItemId = world.PlovItemId, qty = 6 } },
            paymentMethod = "cash",
        }, Ct);

        Assert.Equal((OrderPaymentMethod.Card, "achchiq emas", 132_000L), (afterChange.Order.PaymentMethod, afterChange.Order.Comment, afterChange.Order.Subtotal));
        Assert.Equal((4, 1), (await CustomerApi.SoldAsync(Services, world.PlovItemId), await CustomerApi.SoldAsync(Services, world.SaladItemId)));
        await CustomerApi.AssertProblemAsync(tooMany, HttpStatusCode.Conflict, "sold_out");
        Assert.Equal(4, await CustomerApi.SoldAsync(Services, world.PlovItemId)); // the refused change changed nothing

        using var cancelled = await client.PostAsJsonAsync($"/api/customer/orders/{orderId}/cancel", new { }, Ct);
        var afterCancel = await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, cancelled);
        Assert.Equal((OrderStatus.Cancelled, false), (afterCancel.Order.Status, afterCancel.Order.Editable));
        Assert.Equal((0, 0), (await CustomerApi.SoldAsync(Services, world.PlovItemId), await CustomerApi.SoldAsync(Services, world.SaladItemId)));

        // After cancelling, a new order is allowed.
        using var again = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    /// <summary>
    /// The customer and the cook have the same order open. Whoever saves second is told that it changed, whichever side it
    /// is, and nothing is written over; an app that sends no version (opened before the release) saves as before.
    /// </summary>
    [Fact]
    public async Task Change_OfAnOrderTheOtherSideChangedMeanwhile_IsOrderChanged_OnBothSides()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 50);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        using var cook = fixture.CreateClient(CustomerApi.CookToken(Services, world.Cook));
        using var placedResponse = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 2)]));
        var placed = (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, placedResponse)).Order;
        var opened = (await CookOrderAsync()).Version;
        Assert.Equal(placed.Version, opened); // one order, one version on both screens

        var ofCustomer = await SaveAsync(client, 3, opened);
        await RefusedAsync(cook, 1, opened);
        Assert.Equal(3, await CustomerApi.SoldAsync(Services, world.PlovItemId));

        var ofCook = await SaveAsync(cook, 4, ofCustomer);
        await RefusedAsync(client, 5, ofCustomer);
        Assert.Equal(4, await CustomerApi.SoldAsync(Services, world.PlovItemId));

        Assert.Equal(ofCook, (await CustomerApi.GetAsync<CustomerOrderResponse>(Services, client, $"/api/customer/orders/{placed.Id}")).Version);
        await SaveAsync(client, 5, version: null);
        Assert.Equal(5, await CustomerApi.SoldAsync(Services, world.PlovItemId));

        async Task<string?> SaveAsync(HttpClient side, int plov, string? version)
        {
            using var response = await PutAsync(side, plov, version);
            return (await CustomerApi.ReadAsync<JsonElement>(Services, response)).GetProperty("order").GetProperty("version").GetString();
        }

        async Task RefusedAsync(HttpClient side, int plov, string? version)
        {
            using var response = await PutAsync(side, plov, version);
            await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "order_changed");
        }

        Task<HttpResponseMessage> PutAsync(HttpClient side, int plov, string? version) => side.PutAsJsonAsync(
            side == cook ? $"/api/cook/orders/{placed.Id}" : $"/api/customer/orders/{placed.Id}",
            new
            {
                addressId = world.AddressId,
                items = new[] { new { menuItemId = world.PlovItemId, qty = plov } },
                paymentMethod = "cash",
                expectedVersion = version,
            },
            Ct);

        async Task<CookOrderDetail> CookOrderAsync() =>
            (await CustomerApi.GetAsync<MenuOrdersResponse>(Services, cook, $"/api/cook/menus/{world.MenuId}/orders")).Orders.Single();
    }

    /// <summary>
    /// The customer agrees to what the cart shows. When it costs something else by now (the cook changed the delivery
    /// terms), the refusal names the cost, and the next try is sent with it; a request without it is not compared.
    /// </summary>
    [Fact]
    public async Task OrderAndEdit_AtAnotherCostThanTheCustomerSaw_AreRefusedWithTheCost()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var client = fixture.CreateClient((await CustomerApi.CustomerAsync(Services, world)).Token);
        var total = 0L;

        await RefusedAsync(plov: 1, orderId: null);
        using (var agreed = await SendAsync(plov: 1, orderId: null, total))
        {
            var order = (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, agreed)).Order;
            Assert.Equal(total, order.Total);
            await RefusedAsync(plov: 2, order.Id);
            using var edited = await SendAsync(plov: 2, order.Id, total);
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
            using var unchecked_ = await SendAsync(plov: 1, order.Id, expected: null);
            Assert.Equal(HttpStatusCode.OK, unchecked_.StatusCode);
        }

        async Task RefusedAsync(int plov, long? orderId)
        {
            using var response = await SendAsync(plov, orderId, expected: 1);
            await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "cost_changed");
            var cost = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("cost");
            Assert.False(cost.GetProperty("customerPaysDriver").GetBoolean());
            total = cost.GetProperty("total").GetInt64();
        }

        Task<HttpResponseMessage> SendAsync(int plov, long? orderId, long? expected)
        {
            var body = new
            {
                clientRequestId = Guid.NewGuid(),
                items = new[] { new { menuItemId = world.PlovItemId, qty = plov } },
                paymentMethod = "cash",
                expected = expected is null ? null : new { total = expected, customerPaysDriver = false },
            };
            return orderId is null
                ? client.PostAsJsonAsync($"/api/customer/menus/{world.MenuId}/orders", body, Ct)
                : client.PutAsJsonAsync($"/api/customer/orders/{orderId}", body, Ct);
        }
    }

    [Fact]
    public async Task WithoutProfile_Or_WithoutAddress_OrderIsRefused_AndNothingIsTaken()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var newcomer = await CustomerApi.CustomerAsync(Services, world, withProfile: false);
        var addressless = await CustomerApi.CustomerAsync(Services, world, withAddress: false);
        using var newcomerClient = fixture.CreateClient(newcomer.Token);
        using var addresslessClient = fixture.CreateClient(addressless.Token);

        using var noProfile = await CustomerApi.PlaceAsync(newcomerClient, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));
        using var noAddress = await CustomerApi.PlaceAsync(addresslessClient, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));

        await CustomerApi.AssertProblemAsync(noProfile, HttpStatusCode.Conflict, "profile_required");
        await CustomerApi.AssertProblemAsync(noAddress, HttpStatusCode.Conflict, "address_required");
        Assert.Equal(0, await CustomerApi.SoldAsync(Services, world.PlovItemId));
    }

    /// <summary>The cook's "customer view" is a separate read-only session: no order, no profile row for the cook.</summary>
    [Fact]
    public async Task CookPreview_CanReadTheMenu_CannotOrder_AndCreatesNoProfile()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var client = fixture.CreateClient(await CustomerApi.PreviewTokenAsync(fixture, world.Cook));

        using var meResponse = await client.GetAsync("/api/customer/me", Ct);
        var me = System.Text.Json.Nodes.JsonNode.Parse(await meResponse.Content.ReadAsStringAsync(Ct))!;
        var menu = await CustomerApi.GetAsync<CustomerMenuResponse>(Services, client, $"/api/customer/menus/{world.MenuId}");
        using var profile = await client.PostAsJsonAsync("/api/customer/profile", new { }, Ct);
        using var order = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));

        Assert.True(me["isPreview"]!.GetValue<bool>());
        Assert.Null(me["profile"]);
        Assert.Equal(2, menu.Items.Count);
        await CustomerApi.AssertProblemAsync(profile, HttpStatusCode.Forbidden, "cook_preview");
        await CustomerApi.AssertProblemAsync(order, HttpStatusCode.Forbidden, "cook_preview");
        Assert.Equal(0, await CustomerApi.SoldAsync(Services, world.PlovItemId));
        await using var scope = Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().CookCustomers.IgnoreQueryFilters()
            .AnyAsync(row => row.CookId == world.Cook.CookId && row.UserId == world.Cook.OwnerUserId, Ct));
    }

    /// <summary>
    /// "To'lanmagan" (credit is gone, 2026-12-07): the ledger's unpaid amount and the cook's card; an order of a menu
    /// that has not closed is not unpaid yet.
    /// </summary>
    [Fact]
    public async Task Balance_IsTheLedgersUnpaidAmount_WithTheCard()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        await LedgerAsync(world, customer, -20_000);
        using var client = fixture.CreateClient(customer.Token);

        using var open = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(paymentMethod: "card", lines: [(world.PlovItemId, 2)]));
        var balance = await CustomerApi.GetAsync<CustomerBalanceResponse>(Services, client, "/api/customer/balance");

        Assert.Equal(HttpStatusCode.Created, open.StatusCode);
        Assert.Equal(new CustomerBalanceResponse(20_000, new PaymentCardResponse("8600 1234 5678 9012", "MALIKA K")), balance);
    }

    [Fact]
    public async Task History_IsPaged_NewestFirst_AndShowsOnlyOwnOrders()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        var other = await CustomerApi.CustomerAsync(Services, world);
        var secondMenu = await SecondMenuAsync(world);
        using var client = fixture.CreateClient(customer.Token);
        using var otherClient = fixture.CreateClient(other.Token);
        using var a = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));
        using var b = await CustomerApi.PlaceAsync(client, secondMenu.MenuId, CustomerApi.OrderBody(lines: [(secondMenu.ItemId, 1)]));
        using var c = await CustomerApi.PlaceAsync(otherClient, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));
        var first = (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, a)).Order.Id;
        var second = (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, b)).Order.Id;

        var page1 = await CustomerApi.GetAsync<CustomerOrdersPage>(Services, client, "/api/customer/orders?limit=1");
        var page2 = await CustomerApi.GetAsync<CustomerOrdersPage>(Services, client, $"/api/customer/orders?limit=1&before={page1.NextBefore}");
        var detail = await CustomerApi.GetAsync<CustomerOrderResponse>(Services, client, $"/api/customer/orders/{first}");

        Assert.Equal([second], page1.Orders.Select(order => order.Id));
        Assert.Equal([first], page2.Orders.Select(order => order.Id));
        Assert.Null(page2.NextBefore);
        Assert.Equal((world.PlovDishId, "Plov"), (detail.Items.Single().DishId, detail.Items.Single().Name));
    }

    /// <summary>SPEC "Boshqa qoidalar": the order API takes up to 30 requests a minute from one user.</summary>
    [Fact]
    public async Task OrderApi_31stRequestInAMinute_Gets429_OtherUsersAreNotAffected()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        var neighbour = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        using var neighbourClient = fixture.CreateClient(neighbour.Token);

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 31; i++)
        {
            using var response = await client.PostAsJsonAsync("/api/customer/orders/999999999/cancel", new { }, Ct);
            statuses.Add(response.StatusCode);
        }

        using var neighbourResponse = await CustomerApi.PlaceAsync(neighbourClient, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));

        Assert.All(statuses.Take(30), status => Assert.Equal(HttpStatusCode.NotFound, status));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[30]);
        Assert.Equal(HttpStatusCode.Created, neighbourResponse.StatusCode);
    }

    // ---- helpers ----

    private async Task<CustomerPlacedOrderResponse> ChangeAsync(HttpClient client, long orderId, string paymentMethod, params (long Item, int Qty)[] lines)
    {
        using var response = await client.PutAsJsonAsync($"/api/customer/orders/{orderId}", new
        {
            items = lines.Select(line => new { menuItemId = line.Item, qty = line.Qty }).ToArray(),
            paymentMethod,
        }, Ct);
        return await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, response);
    }

    private async Task<int> LiveOrdersAsync(long menuId)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().Orders.IgnoreQueryFilters()
            .CountAsync(order => order.MenuId == menuId && order.Status != OrderStatus.Cancelled, Ct);
    }

    /// <summary>Another open menu of the cook (tomorrow) with one unlimited 35 000 dish: a second order for the same customer.</summary>
    private async Task<(long MenuId, long ItemId)> SecondMenuAsync(CustomerWorld world)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var dish = new Domain.Menus.Dish { CookId = world.Cook.CookId, Name = "Lag'mon", Category = DishCategory.FirstCourse, Price = 30_000 };
        var menu = new DailyMenu
        {
            CookId = world.Cook.CookId,
            Date = Domain.TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(1),
            DeadlineAt = DateTimeOffset.UtcNow.AddDays(1),
            Status = MenuStatus.Open,
        };
        db.AddRange(dish, menu);
        await db.SaveChangesAsync(Ct);
        var item = new DailyMenuItem { CookId = world.Cook.CookId, MenuId = menu.Id, DishId = dish.Id, Price = 30_000 };
        db.Add(item);
        await db.SaveChangesAsync(Ct);
        return (menu.Id, item.Id);
    }

    private async Task LedgerAsync(CustomerWorld world, SeededCustomer customer, long amount)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        db.LedgerEntries.Add(new LedgerEntry
        {
            CookId = world.Cook.CookId, CookCustomerId = customer.ProfileId!.Value, Type = LedgerEntryType.Adjustment, Amount = amount,
        });
        await db.SaveChangesAsync(Ct);
    }
}
