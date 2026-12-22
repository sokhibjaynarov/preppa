using System.Net;
using System.Net.Http.Json;
using Preppa.Api.Cooks;
using Preppa.Domain.Orders;

namespace Preppa.Api.Tests.Cooks;

public sealed class OrderEndpointsTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    // ---- Phone customers ----

    [Fact]
    public async Task PhoneCustomer_CreateAndList()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var address = await AddressAsync(api);

        var created = await api.PostAsync<CookCustomerResponse>("/api/cook/customers", new { name = "Dilnoza", phone = "90 111 22 33", addressId = address });

        Assert.Equal(("Dilnoza", "+998901112233", (long?)address), (created.FirstName, created.Phone, created.AddressId));
        var list = await api.GetAsync<List<CookCustomerResponse>>("/api/cook/customers?query=dil");
        Assert.Equal([created.Id], list.Select(customer => customer.Id));
        Assert.Empty(await api.GetAsync<List<CookCustomerResponse>>("/api/cook/customers?query=zzz"));
    }

    [Fact]
    public async Task PhoneCustomer_SamePhoneTwice_Returns409WithExistingId()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var first = await api.PostAsync<CookCustomerResponse>("/api/cook/customers", new { name = "Dilnoza", phone = "+998 90 111 22 34" });

        using var response = await api.Client.PostAsJsonAsync("/api/cook/customers", new { name = "Boshqa", phone = "901112234" }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("customer_exists", await DishEndpointsTests.CodeAsync(response));
        Assert.Equal(first.Id, await MenuEndpointsTests.ExistingIdAsync(response, "existingCustomerId"));
    }

    /// <summary>A double tap or two devices: one phone is one profile, the others are told which. Another cook's is their own.</summary>
    [Fact]
    public async Task PhoneCustomer_SamePhoneInParallel_OneProfile_TheOthersNameIt()
    {
        using var api = await CookApi.CreateAsync(fixture);
        using var other = await CookApi.CreateAsync(fixture);
        for (var round = 0; round < 5; round++)
        {
            string[] spellings = [$"+998 90 123 10 0{round}", $"90123100{round}", $"998 90 123-10-0{round}", $"90 123 10 0{round}"];

            var responses = await Task.WhenAll(
                spellings.Select(phone => AddAsync(api, phone)).Append(AddAsync(other, spellings[0])));

            var mine = responses[..4];
            var created = Assert.Single(mine, answer => answer.Status == HttpStatusCode.Created);
            Assert.All(mine.Where(answer => answer != created), answer => Assert.Equal((HttpStatusCode.Conflict, created.Id), (answer.Status, answer.Id)));
            Assert.Equal(HttpStatusCode.Created, responses[4].Status);
            var listed = await api.GetAsync<List<CookCustomerResponse>>($"/api/cook/customers?query=90123100{round}");
            Assert.Equal([created.Id], listed.Select(customer => customer.Id));
        }

        static async Task<(HttpStatusCode Status, long Id)> AddAsync(CookApi cook, string phone)
        {
            using var response = await cook.Client.PostAsJsonAsync("/api/cook/customers", new { name = "Dilnoza", phone }, CookApi.Json, Ct);
            return (response.StatusCode, response.StatusCode == HttpStatusCode.Created
                ? (await response.Content.ReadFromJsonAsync<CookCustomerResponse>(CookApi.Json, Ct))!.Id
                : await MenuEndpointsTests.ExistingIdAsync(response, "existingCustomerId"));
        }
    }

    [Theory]
    [InlineData("", "901112235")]
    [InlineData("Dilnoza", "12")]
    public async Task PhoneCustomer_Invalid_Returns400(string name, string phone)
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var response = await api.Client.PostAsJsonAsync("/api/cook/customers", new { name, phone }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Orders on behalf of a customer ----

    [Fact]
    public async Task Place_OnBehalf_CreatesOrderWithAmounts()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (menu, customer, address) = await SetupAsync(api);

        var placed = await PlaceAsync(api, menu, customer, (menu.Items[0].Id, 2));

        Assert.Equal(HttpStatusCode.Created, placed.Status);
        var order = placed.Body!.Order;
        Assert.Equal((customer, address, 60_000L, 5_000L, 65_000L, OrderStatus.Accepted), (order.CustomerId, order.AddressId, order.Subtotal, order.DeliveryFee, order.Total, order.Status));
        Assert.Equal("Dilnoza", order.CustomerName);
        Assert.Equal([(menu.Items[0].Id, 2)], order.Items.Select(item => (item.MenuItemId, item.Qty)));
    }

    [Fact]
    public async Task Place_SameRequestIdTwice_Returns200WithSameOrder()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (menu, customer, _) = await SetupAsync(api);
        var requestId = Guid.NewGuid();

        var first = await PlaceAsync(api, menu, customer, requestId, (menu.Items[0].Id, 1));
        var second = await PlaceAsync(api, menu, customer, requestId, (menu.Items[0].Id, 1));

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (first.Status, second.Status));
        Assert.Equal(first.Body!.Order.Id, second.Body!.Order.Id);
    }

    /// <summary>A lost answer, then another quantity under the same id: the stored order is named, not confirmed.</summary>
    [Fact]
    public async Task Place_SameRequestIdWithOtherLines_Returns409WithExistingId()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (menu, customer, _) = await SetupAsync(api);
        var requestId = Guid.NewGuid();
        var first = await PlaceAsync(api, menu, customer, requestId, (menu.Items[0].Id, 1));

        using var response = await PostOrderAsync(api, menu.Id, customer, requestId, (menu.Items[0].Id, 3));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("already_ordered", await DishEndpointsTests.CodeAsync(response));
        Assert.Equal(first.Body!.Order.Id, await MenuEndpointsTests.ExistingIdAsync(response, "existingOrderId"));
    }

    [Fact]
    public async Task Place_SecondOrderOtherRequestId_Returns409WithExistingId()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (menu, customer, _) = await SetupAsync(api);
        var first = await PlaceAsync(api, menu, customer, (menu.Items[0].Id, 1));

        using var response = await PostOrderAsync(api, menu.Id, customer, Guid.NewGuid(), (menu.Items[0].Id, 1));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("already_ordered", await DishEndpointsTests.CodeAsync(response));
        Assert.Equal(first.Body!.Order.Id, await MenuEndpointsTests.ExistingIdAsync(response, "existingOrderId"));
    }

    [Fact]
    public async Task Place_OverLimit_Returns409SoldOut()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (menu, customer, _) = await SetupAsync(api);

        using var response = await PostOrderAsync(api, menu.Id, customer, Guid.NewGuid(), (menu.Items[0].Id, 6)); // limit 5

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("sold_out", await DishEndpointsTests.CodeAsync(response));
    }

    [Fact]
    public async Task Place_AfterCloseNow_IsALatePhoneOrder()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (menu, customer, _) = await SetupAsync(api);
        await api.PostAsync<MenuResponse>($"/api/cook/menus/{menu.Id}/close-now", new { });

        var placed = await PlaceAsync(api, menu, customer, (menu.Items[0].Id, 1));

        // Step 7: the cook may still add a phone order to a closed menu; it is already "preparing".
        Assert.Equal(HttpStatusCode.Created, placed.Status);
        Assert.Equal(OrderStatus.Preparing, placed.Body!.Order.Status);
    }

    [Fact]
    public async Task ChangeAndCancel_MovePortions()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (menu, customer, address) = await SetupAsync(api);
        var placed = await PlaceAsync(api, menu, customer, (menu.Items[0].Id, 2));
        var orderId = placed.Body!.Order.Id;

        var changed = await api.PutAsync<PlacedOrderResponse>($"/api/cook/orders/{orderId}", new
        {
            addressId = address, items = new[] { new { menuItemId = menu.Items[0].Id, qty = 4 } }, paymentMethod = "card", comment = "Piyozsiz",
        });
        Assert.Equal((4, OrderPaymentMethod.Card, "Piyozsiz"), (changed.Order.Items.Single().Qty, changed.Order.PaymentMethod, changed.Order.Comment));
        Assert.Equal(4, (await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}")).Items[0].SoldCount);

        var cancelled = await api.PostAsync<PlacedOrderResponse>($"/api/cook/orders/{orderId}/cancel", new { });
        Assert.Equal(OrderStatus.Cancelled, cancelled.Order.Status);
        Assert.Equal(0, (await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}")).Items[0].SoldCount);
    }

    [Fact]
    public async Task MenuOrders_ListsWithDishAndAddressTotals()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (menu, customer, address) = await SetupAsync(api);
        var other = await api.PostAsync<CookCustomerResponse>("/api/cook/customers", new { name = "Jasur", phone = "90 222 33 44", addressId = address });
        await PlaceAsync(api, menu, customer, (menu.Items[0].Id, 2));
        await PlaceAsync(api, menu, other.Id, (menu.Items[0].Id, 1));
        var cancelled = await api.PostAsync<CookCustomerResponse>("/api/cook/customers", new { name = "Bekor", phone = "90 222 33 45", addressId = address });
        var toCancel = await PlaceAsync(api, menu, cancelled.Id, (menu.Items[0].Id, 1));
        await api.PostAsync<PlacedOrderResponse>($"/api/cook/orders/{toCancel.Body!.Order.Id}/cancel", new { });

        var list = await api.GetAsync<MenuOrdersResponse>($"/api/cook/menus/{menu.Id}/orders");

        Assert.Equal(3, list.Orders.Count);
        var dish = Assert.Single(list.Dishes);
        Assert.Equal((menu.Items[0].Id, 3), (dish.MenuItemId, dish.Qty));
        var byAddress = Assert.Single(list.Addresses);
        Assert.Equal((address, 2, 65_000L + 35_000L), (byAddress.AddressId, byAddress.Orders, byAddress.Total));
    }

    // ---- Isolation ----

    [Fact]
    public async Task OtherCooksOrdersAndCustomers_Return404()
    {
        using var a = await CookApi.CreateAsync(fixture);
        using var b = await CookApi.CreateAsync(fixture);
        var (menuB, customerB, addressB) = await SetupAsync(b);
        var orderB = (await PlaceAsync(b, menuB, customerB, (menuB.Items[0].Id, 1))).Body!.Order.Id;
        var (menuA, _, addressA) = await SetupAsync(a);

        HttpResponseMessage[] responses =
        [
            await a.Client.GetAsync($"/api/cook/menus/{menuB.Id}/orders", Ct),
            await a.Client.GetAsync($"/api/cook/orders/{orderB}", Ct),
            await a.Client.GetAsync($"/api/cook/customers/{customerB}", Ct),
            await a.Client.PutAsJsonAsync($"/api/cook/orders/{orderB}", new { addressId = addressA, items = new[] { new { menuItemId = menuB.Items[0].Id, qty = 2 } }, paymentMethod = "cash" }, CookApi.Json, Ct),
            await a.Client.PostAsJsonAsync($"/api/cook/orders/{orderB}/cancel", new { }, Ct),
            await PostOrderAsync(a, menuB.Id, customerB, Guid.NewGuid(), (menuB.Items[0].Id, 1)),
        ];

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));

        // A's own menu with B's customer: the customer does not exist for A.
        using var foreignCustomer = await PostOrderAsync(a, menuA.Id, customerB, Guid.NewGuid(), (menuA.Items[0].Id, 1));
        Assert.Equal(HttpStatusCode.BadRequest, foreignCustomer.StatusCode);
        Assert.DoesNotContain(customerB, (await a.GetAsync<List<CookCustomerResponse>>("/api/cook/customers")).Select(c => c.Id));
        Assert.Equal(1, (await b.GetAsync<MenuResponse>($"/api/cook/menus/{menuB.Id}")).Items[0].SoldCount);
        _ = addressB;
    }

    // ---- helpers ----

    private static async Task<long> AddressAsync(CookApi api) =>
        (await api.PostAsync<AddressResponse>("/api/cook/addresses", new { name = "IT Park", lat = 41.3111, lng = 69.2797 })).Id;

    /// <summary>An open menu (plov 30 000, limit 5), an address with 5 000 delivery and a phone customer there.</summary>
    private static async Task<(MenuResponse Menu, long Customer, long Address)> SetupAsync(CookApi api)
    {
        var address = await AddressAsync(api);
        await api.PutAsync<DeliveryTermsResponse>("/api/cook/delivery", new { mode = "fixed", fixedFee = 5_000 });
        var menu = await MenuEndpointsTests.PublishedAsync(api);
        var customer = await api.PostAsync<CookCustomerResponse>(
            "/api/cook/customers", new { name = "Dilnoza", phone = $"90 {Random.Shared.Next(100, 999)} {Random.Shared.Next(10, 99)} {Random.Shared.Next(10, 99)}", addressId = address });
        return (menu, customer.Id, address);
    }

    private static Task<(HttpStatusCode Status, PlacedOrderResponse? Body)> PlaceAsync(
        CookApi api, MenuResponse menu, long customer, params (long Item, int Qty)[] lines) =>
        PlaceAsync(api, menu, customer, Guid.NewGuid(), lines);

    private static async Task<(HttpStatusCode Status, PlacedOrderResponse? Body)> PlaceAsync(
        CookApi api, MenuResponse menu, long customer, Guid requestId, params (long Item, int Qty)[] lines)
    {
        using var response = await PostOrderAsync(api, menu.Id, customer, requestId, lines);
        var body = response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<PlacedOrderResponse>(CookApi.Json, Ct) : null;
        return (response.StatusCode, body);
    }

    private static Task<HttpResponseMessage> PostOrderAsync(
        CookApi api, long menuId, long customer, Guid requestId, params (long Item, int Qty)[] lines) =>
        api.Client.PostAsJsonAsync($"/api/cook/menus/{menuId}/orders", new
        {
            clientRequestId = requestId,
            cookCustomerId = customer,
            items = lines.Select(line => new { menuItemId = line.Item, qty = line.Qty }).ToArray(),
            paymentMethod = "cash",
        }, CookApi.Json, Ct);
}
