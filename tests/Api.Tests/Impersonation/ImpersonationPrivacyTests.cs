using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Auth;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Deadlines;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Tests.Impersonation;

/// <summary>
/// Step 14 acceptance 2 and plan decision 4: an admin acting as the cook ("Oshpaz nomidan kirish") never sees a personal
/// address (no name, text, entrance, floor, apartment, landmark, note or point: <c>hidden = true</c>) in any
/// <c>/api/cook</c> answer; a support session sees customer and contact phones only masked (<c>+998 90 *** ** 67</c>),
/// the owner sees them whole. Every <c>GET /api/cook*</c> route comes from the API's route table, so a new one (step 13's
/// courier too) is called as soon as it is mapped; a route parameter the seed cannot fill fails the test.
/// </summary>
public sealed class ImpersonationPrivacyTests(ApiPostgresFixture fixture)
{
    private const string Sentinel = "sentinel-personal";
    private const string CustomerName = "Aziza";
    private const string CustomerPhone = "+998901234567";
    private const string MaskedCustomerPhone = "+998 90 *** ** 67";
    private const string MaskedContactPhone = "+998 90 *** ** 77";
    private const double Lat = 41.2875;
    private const double Lng = 69.2041;

    private static readonly string[] Points = ["41.2875", "69.2041"];

    /// <summary>The start of every courier link URL (<c>{MiniAppUrl}c/&lt;token&gt;</c>).</summary>
    private static readonly string CourierPage = ApiFactory.MiniAppUrl + "c/";

    private ImpersonationApi Api => ImpersonationApi.For(fixture);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Today's menu, closed: a Telegram customer's order to the shared address (contact phone
    /// <see cref="CustomerApi.AddressContactPhone"/>) and the cook's phone order for <see cref="CustomerName"/>
    /// (<see cref="CustomerPhone"/>) to a personal address whose every field carries <see cref="Sentinel"/>.
    /// </summary>
    private sealed record World(
        CustomerWorld Base, long PhoneCustomerId, long PersonalAddressId, long PersonalOrderId, long SharedOrderId,
        string TelegramCustomerPhone, long ReceiptId, long BonusId)
    {
        public long CookId => Base.Cook.CookId;

        /// <summary>Every phone the seed put where a cook answer can show it.</summary>
        public string[] Phones => [CustomerPhone, TelegramCustomerPhone, CustomerApi.AddressContactPhone];
    }

    [Fact]
    public async Task EveryCookGet_HidesPersonalAddress_Owner()
    {
        var world = await SeedAsync();
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var session = await Api.SessionAsync(owner, world.CookId, write: true);

        var replies = await EveryGetAsync(world, session.Token, impersonating: true);

        AssertNoPersonalAddress(replies);
        Assert.Contains(replies, reply => reply.Reply.Body.Contains("\"hidden\":true", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EveryCookGet_HidesPersonalAddress_Support()
    {
        var world = await SeedAsync();
        var support = await Api.AdminAsync(AdminRole.Support);
        var session = await Api.SessionAsync(support, world.CookId);

        var replies = await EveryGetAsync(world, session.Token, impersonating: true);

        AssertNoPersonalAddress(replies);
        Assert.Contains(replies, reply => reply.Reply.Body.Contains("\"hidden\":true", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SupportSession_MasksCustomerPhones()
    {
        var world = await SeedAsync();
        var support = await Api.AdminAsync(AdminRole.Support);
        var session = await Api.SessionAsync(support, world.CookId);

        var replies = await EveryGetAsync(world, session.Token, impersonating: true);

        foreach (var (route, reply) in replies)
        {
            foreach (var phone in world.Phones)
            {
                Assert.False(reply.Body.Contains(phone, StringComparison.Ordinal) || reply.Body.Contains(phone[1..], StringComparison.Ordinal),
                    $"{route} shows the whole phone {phone}: {reply.Body}");
            }
        }

        var all = string.Concat(replies.Select(reply => reply.Reply.Body));
        Assert.Contains(MaskedCustomerPhone, all, StringComparison.Ordinal);
        Assert.Contains(MaskedContactPhone, all, StringComparison.Ordinal);
        Assert.Contains(Preppa.Api.Admin.PhoneMask.Mask(world.TelegramCustomerPhone), all, StringComparison.Ordinal);

        // Field by field: the customer card, the customer list, the orders, the delivery list, the shared address.
        var card = (await Api.GetAsync(session.Token, $"/api/cook/customers/{world.PhoneCustomerId}")).Json;
        Assert.Equal(MaskedCustomerPhone, card["phone"]?.GetValue<string>());
        var debt = (await Api.GetAsync(session.Token, $"/api/cook/customers/{world.PhoneCustomerId}/debt")).Json;
        Assert.Equal(MaskedCustomerPhone, debt["phone"]?.GetValue<string>());
        var list = (await Api.GetAsync(session.Token, "/api/cook/customers")).Json.AsArray();
        Assert.Equal(MaskedCustomerPhone, Row(list, "id", world.PhoneCustomerId)["phone"]?.GetValue<string>());
        var orders = (await Api.GetAsync(session.Token, $"/api/cook/menus/{world.Base.MenuId}/orders")).Json["orders"]!.AsArray();
        Assert.Equal(MaskedCustomerPhone, Row(orders, "id", world.PersonalOrderId)["customerPhone"]?.GetValue<string>());
        var stops = (await Api.GetAsync(session.Token, $"/api/cook/menus/{world.Base.MenuId}/summary")).Json["addresses"]!.AsArray();
        Assert.Equal(MaskedCustomerPhone, Row(stops, "kind", "personal")["contactPhone"]?.GetValue<string>());
        Assert.Equal(MaskedContactPhone, Row(stops, "kind", "shared")["contactPhone"]?.GetValue<string>());
        var shared = (await Api.GetAsync(session.Token, $"/api/cook/addresses/{world.Base.AddressId}")).Json;
        Assert.Equal(MaskedContactPhone, shared["contactPhone"]?.GetValue<string>());

        // The cook's own card: support sees only its first and last four digits (settings, the receipt screen).
        foreach (var (route, reply) in replies)
        {
            // Digit-bounded: a timestamp's fraction (".567889") is not the card group.
            Assert.False(Regex.IsMatch(reply.Body, @"(?<!\d)5678(?!\d)"), $"{route} shows the whole card number: {reply.Body}");
        }

        var settings = (await Api.GetAsync(session.Token, "/api/cook/settings")).Json;
        Assert.Equal("8600 **** **** 9012", settings["cardNumber"]?.GetValue<string>());
        var receipts = (await Api.GetAsync(session.Token, $"/api/cook/orders/{world.PersonalOrderId}/receipts")).Json;
        Assert.Equal("8600 **** **** 9012", receipts["card"]!["number"]?.GetValue<string>());

        // Masked phones are no search key either: support never searches by phone.
        var byPhone = await Api.GetAsync(session.Token, "/api/cook/customers?query=1234567");
        Assert.Equal(HttpStatusCode.OK, byPhone.Status);
        Assert.Empty(byPhone.Json.AsArray());
        Assert.Single((await Api.GetAsync(session.Token, $"/api/cook/customers?query={CustomerName}")).Json.AsArray());
    }

    [Fact]
    public async Task OwnerSession_SeesPhones()
    {
        var world = await SeedAsync();
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var session = await Api.SessionAsync(owner, world.CookId);

        var replies = await EveryGetAsync(world, session.Token, impersonating: true);

        var all = string.Concat(replies.Select(reply => reply.Reply.Body));
        foreach (var phone in world.Phones)
        {
            Assert.Contains(phone, all, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("***", all, StringComparison.Ordinal);
        Assert.Contains("5678", (await Api.GetAsync(session.Token, "/api/cook/settings")).Json["cardNumber"]?.GetValue<string>(), StringComparison.Ordinal);
        var stops = (await Api.GetAsync(session.Token, $"/api/cook/menus/{world.Base.MenuId}/summary")).Json["addresses"]!.AsArray();
        Assert.Equal(CustomerPhone, Row(stops, "kind", "personal")["contactPhone"]?.GetValue<string>());
        var byPhone = (await Api.GetAsync(session.Token, "/api/cook/customers?query=1234567")).Json.AsArray();
        Assert.Equal(world.PhoneCustomerId, Assert.Single(byPhone)!["id"]!.GetValue<long>());
    }

    /// <summary>Hidden means every place field null, the kind kept; shared addresses and customer names stay as they are.</summary>
    [Fact]
    public async Task HiddenPersonalAddress_KeepsNoField_SharedStaysVisible()
    {
        var world = await SeedAsync();
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var token = (await Api.SessionAsync(owner, world.CookId)).Token;

        var home = Assert.Single((await Api.GetAsync(token, $"/api/cook/customers/{world.PhoneCustomerId}/addresses")).Json.AsArray())!;
        Assert.Equal(world.PersonalAddressId, home["id"]!.GetValue<long>());
        Assert.True(home["hidden"]!.GetValue<bool>());
        AssertPlaceHidden(home);

        var card = (await Api.GetAsync(token, $"/api/cook/customers/{world.PhoneCustomerId}/debt")).Json;
        Assert.Equal(CustomerName, card["firstName"]!.GetValue<string>());
        var cardHome = Assert.Single(card["addresses"]!.AsArray())!;
        Assert.True(cardHome["hidden"]!.GetValue<bool>());
        AssertPlaceHidden(cardHome);

        var orders = (await Api.GetAsync(token, $"/api/cook/menus/{world.Base.MenuId}/orders")).Json;
        var personal = Row(orders["orders"]!.AsArray(), "id", world.PersonalOrderId);
        Assert.Equal(CustomerName, personal["customerName"]!.GetValue<string>());
        Assert.Null(personal["addressName"]);
        Assert.Equal("personal", personal["address"]!["kind"]!.GetValue<string>());
        Assert.True(personal["address"]!["hidden"]!.GetValue<bool>());
        AssertPlaceHidden(personal["address"]!);
        var shared = Row(orders["orders"]!.AsArray(), "id", world.SharedOrderId);
        Assert.Equal("IT Park", shared["addressName"]!.GetValue<string>());
        Assert.False(shared["address"]!["hidden"]!.GetValue<bool>());
        Assert.Equal("Mirzo Ulug'bek 1", shared["address"]!["addressText"]!.GetValue<string>());
        var personalTotal = Row(orders["addresses"]!.AsArray(), "addressId", world.PersonalAddressId);
        Assert.Equal(CustomerName, personalTotal["name"]!.GetValue<string>());
        Assert.True(personalTotal["hidden"]!.GetValue<bool>());
        Assert.False(Row(orders["addresses"]!.AsArray(), "addressId", world.Base.AddressId)["hidden"]!.GetValue<bool>());

        var stops = (await Api.GetAsync(token, $"/api/cook/menus/{world.Base.MenuId}/summary")).Json["addresses"]!.AsArray();
        var stop = Row(stops, "kind", "personal");
        Assert.True(stop["hidden"]!.GetValue<bool>());
        AssertPlaceHidden(stop);
        Assert.Equal(CustomerName, stop["contactName"]!.GetValue<string>());
        Assert.Equal(CustomerName, Assert.Single(stop["packing"]!.AsArray())!["customerName"]!.GetValue<string>());
        var sharedStop = Row(stops, "kind", "shared");
        Assert.False(sharedStop["hidden"]!.GetValue<bool>());
        Assert.Equal("IT Park", sharedStop["name"]!.GetValue<string>());
        Assert.Equal(41.3111, sharedStop["lat"]!.GetValue<double>());
    }

    /// <summary>Regression: the cook's own token sees its customers' personal addresses and whole phones.</summary>
    [Fact]
    public async Task CookOwnSession_Unchanged()
    {
        var world = await SeedAsync();
        var token = CustomerApi.CookToken(fixture.Services, world.Base.Cook);

        var replies = await EveryGetAsync(world, token, impersonating: false);

        var all = string.Concat(replies.Select(reply => reply.Reply.Body));
        Assert.Contains($"{Sentinel}-name", all, StringComparison.Ordinal);
        Assert.Contains($"{Sentinel}-text", all, StringComparison.Ordinal);
        Assert.Contains($"{Sentinel}-landmark", all, StringComparison.Ordinal);
        Assert.Contains($"{Sentinel}-note", all, StringComparison.Ordinal);
        Assert.All(Points, point => Assert.Contains(point, all, StringComparison.Ordinal));
        Assert.All(world.Phones, phone => Assert.Contains(phone, all, StringComparison.Ordinal));
        Assert.DoesNotContain("\"hidden\":true", all, StringComparison.Ordinal);
        Assert.DoesNotContain("***", all, StringComparison.Ordinal);
        Assert.Contains(CourierPage, all, StringComparison.Ordinal);

        var home = Assert.Single((await Api.GetAsync(token, $"/api/cook/customers/{world.PhoneCustomerId}/addresses")).Json.AsArray())!;
        Assert.Equal($"{Sentinel}-name", home["name"]!.GetValue<string>());
        Assert.Equal(Lat, home["lat"]!.GetValue<double>());
        Assert.False(home["hidden"]!.GetValue<bool>());
        var orders = (await Api.GetAsync(token, $"/api/cook/menus/{world.Base.MenuId}/orders")).Json;
        var personal = Row(orders["orders"]!.AsArray(), "id", world.PersonalOrderId);
        Assert.Equal($"{Sentinel}-name", personal["addressName"]!.GetValue<string>());
        Assert.Equal($"{Sentinel}-text", personal["address"]!["addressText"]!.GetValue<string>());
        Assert.Equal(CustomerPhone, personal["customerPhone"]!.GetValue<string>());
        Assert.Equal(
            $"{CustomerName} ({Sentinel}-name)",
            Row(orders["addresses"]!.AsArray(), "addressId", world.PersonalAddressId)["name"]!.GetValue<string>());
        var stop = Row((await Api.GetAsync(token, $"/api/cook/menus/{world.Base.MenuId}/summary")).Json["addresses"]!.AsArray(), "kind", "personal");
        Assert.Equal($"{Sentinel}-name", stop["name"]!.GetValue<string>());
        Assert.Equal(Lng, stop["lng"]!.GetValue<double>());
        Assert.Equal(CustomerPhone, stop["contactPhone"]!.GetValue<string>());
    }

    private async Task<World> SeedAsync()
    {
        var services = fixture.Services;
        var world = await CustomerApi.SeedWorldAsync(services, plovLimit: 10);
        var (telegramCustomer, sharedOrderId) = await DeadlineWorld.OrderAsync(fixture, world, "Dilnoza");

        using var cook = DeadlineWorld.CookClient(fixture, world.Cook);
        var customer = await ReadAsync(await cook.PostAsJsonAsync("/api/cook/customers", new { name = CustomerName, phone = "90 123 45 67" }, Ct));
        var customerId = customer["id"]!.GetValue<long>();
        var home = await ReadAsync(await cook.PostAsJsonAsync($"/api/cook/customers/{customerId}/addresses", new
        {
            name = $"{Sentinel}-name",
            lat = Lat,
            lng = Lng,
            addressText = $"{Sentinel}-text",
            entrance = $"{Sentinel}-entrance",
            floor = $"{Sentinel}-floor",
            apartment = $"{Sentinel}-apartment",
            landmark = $"{Sentinel}-landmark",
            note = $"{Sentinel}-note",
        }, Ct));
        var homeId = home["id"]!.GetValue<long>();
        var placed = await ReadAsync(await cook.PostAsJsonAsync($"/api/cook/menus/{world.MenuId}/orders", new
        {
            clientRequestId = Guid.NewGuid(),
            cookCustomerId = customerId,
            addressId = homeId,
            items = new[] { new { menuItemId = world.PlovItemId, qty = 1 } },
            paymentMethod = "cash",
        }, Ct));
        await DeadlineWorld.CloseMenuAsync(services, world);

        // Step 13: a courier link over both stops, with the courier's cash pending on the personal order.
        var personalOrderId = placed["order"]!["id"]!.GetValue<long>();
        var link = await ReadAsync(await cook.PostAsJsonAsync($"/api/cook/menus/{world.MenuId}/courier-links",
            new { courierName = "Jasur", addressIds = new[] { world.AddressId, homeId } }, Ct));
        var courierUrl = link["url"]!.GetValue<string>();
        using (var courier = fixture.CreateClient())
        {
            courier.DefaultRequestHeaders.Add("X-Courier-Token", courierUrl[(courierUrl.LastIndexOf('/') + 1)..]);
            await ReadAsync(await courier.PostAsJsonAsync("/api/courier/cash", new { orderId = personalOrderId, amount = 1_000, clientRequestId = Guid.NewGuid() }, Ct));
        }

        var telegramPhone = await DeadlineWorld.WithDbAsync(services, db => db.Users.IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.Id == telegramCustomer.UserId).Select(user => user.Phone!).SingleAsync(Ct));
        // Step 16: a card receipt on the personal order (its image is the cook's and the customer's only).
        var phoneUserId = await DeadlineWorld.WithDbAsync(services, db => db.CookCustomers.IgnoreQueryFilters([TenantFilter.Name])
            .Where(profile => profile.Id == customerId).Select(profile => profile.UserId).SingleAsync(Ct));
        var receiptId = await Receipts.ReceiptSeed.AddAsync(services, world.Cook.CookId, customerId, personalOrderId, phoneUserId);
        var bonus = await ReadAsync(await cook.PostAsJsonAsync("/api/cook/bonuses", new { name = "Non" }, Ct));
        return new World(world, customerId, homeId, personalOrderId, sharedOrderId, telegramPhone, receiptId, bonus["id"]!.GetValue<long>());
    }

    /// <summary>
    /// Every <c>GET /api/cook*</c> route of the API, its route values from <paramref name="world"/>. A forbidden route
    /// (<see cref="TenantEndpointExtensions.ImpersonationForbidden"/>) answers 403 to an impersonation token; every other
    /// answer must be 200, so no route passes by failing.
    /// </summary>
    private async Task<List<(string Route, Reply Reply)>> EveryGetAsync(World world, string token, bool impersonating)
    {
        var routes = fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/cook", StringComparison.Ordinal) == true
                && endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("GET") == true)
            .Select(endpoint => endpoint.RoutePattern.RawText!)
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.Contains("/api/cook/menus/{id:long}/orders", routes);
        Assert.Contains("/api/cook/menus/{id:long}/summary", routes);
        Assert.Contains("/api/cook/customers/{id:long}/addresses", routes);
        Assert.Contains("/api/cook/customers/{id:long}/debt", routes);

        var replies = new List<(string, Reply)>();
        foreach (var route in routes)
        {
            var path = Fill(route, world);
            var reply = await Api.GetAsync(token, path);
            Assert.True((int)reply.Status < 500, $"GET {path}: {(int)reply.Status} {reply.Body}");
            if (impersonating && TenantEndpointExtensions.ImpersonationForbidden.Contains($"GET {route}"))
            {
                Assert.True(reply.Status == HttpStatusCode.Forbidden, $"GET {path}: {(int)reply.Status} {reply.Body}");
                Assert.Equal("impersonation_not_allowed", reply.Code);
            }
            else
            {
                Assert.True(reply.Status == HttpStatusCode.OK, $"GET {path}: {(int)reply.Status} {reply.Body}");
            }

            replies.Add((route, reply));
        }

        return replies;
    }

    /// <summary>
    /// The route with each parameter set to the seeded row it names, found by the route up to that parameter
    /// (<c>/api/cook/menus/{id:long}</c> → the menu). A parameter with no seeded row fails here, never silently.
    /// </summary>
    private static string Fill(string route, World world)
    {
        var values = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["/api/cook/addresses/{id:long}"] = world.Base.AddressId,
            ["/api/cook/customers/{id:long}"] = world.PhoneCustomerId,
            ["/api/cook/customers/{id:long}/addresses/{addressId:long}"] = world.PersonalAddressId,
            ["/api/cook/dishes/{id:long}"] = world.Base.PlovDishId,
            ["/api/cook/sets/{id:long}"] = world.Base.SetId,
            ["/api/cook/bonuses/{id:long}"] = world.BonusId,
            ["/api/cook/groups/{id:long}"] = world.Base.GroupId,
            ["/api/cook/menus/{id:long}"] = world.Base.MenuId,
            ["/api/cook/menus/{id:long}/addresses/{addressId:long}"] = world.Base.AddressId,
            ["/api/cook/menus/{id:long}/items/{itemId:long}"] = world.Base.PlovItemId,
            ["/api/cook/menus/{id:long}/posts/{groupId:long}"] = world.Base.GroupId,
            ["/api/cook/orders/{id:long}"] = world.PersonalOrderId,
            ["/api/cook/orders/{id:long}/receipts/{receiptId:long}"] = world.ReceiptId,
        };

        var path = new StringBuilder();
        var index = 0;
        while (route.IndexOf('{', index) is var start and >= 0)
        {
            var end = route.IndexOf('}', start);
            var template = route[..(end + 1)];
            Assert.True(values.TryGetValue(template, out var value),
                $"GET {route}: no seeded row for '{template}': add it to {nameof(ImpersonationPrivacyTests)}.{nameof(Fill)}.");
            path.Append(route, index, start - index).Append(value.ToString(CultureInfo.InvariantCulture));
            index = end + 1;
        }

        return path.Append(route, index, route.Length - index).ToString().TrimEnd('/');
    }

    private static void AssertNoPersonalAddress(List<(string Route, Reply Reply)> replies)
    {
        foreach (var (route, reply) in replies)
        {
            Assert.False(reply.Body.Contains(Sentinel, StringComparison.Ordinal), $"{route} shows the personal address: {reply.Body}");
            Assert.False(Points.Any(point => reply.Body.Contains(point, StringComparison.Ordinal)), $"{route} shows the personal point: {reply.Body}");

            // Step 13: a live courier link opens the personal stop and its phone, so its URL is not shown either.
            Assert.False(reply.Body.Contains(CourierPage, StringComparison.Ordinal), $"{route} shows a courier link: {reply.Body}");
        }
    }

    private static void AssertPlaceHidden(JsonNode address)
    {
        foreach (var field in new[] { "name", "lat", "lng", "addressText", "entrance", "floor", "apartment", "landmark", "note" })
        {
            Assert.True(address[field] is null, $"{field} is shown: {address.ToJsonString()}");
        }
    }

    private static JsonNode Row(JsonArray rows, string key, long value) =>
        Assert.Single(rows, row => row?[key]?.GetValue<long>() == value)!;

    private static JsonNode Row(JsonArray rows, string key, string value) =>
        Assert.Single(rows, row => row?[key]?.GetValue<string>() == value)!;

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
            return JsonNode.Parse(body)!;
        }
    }
}
