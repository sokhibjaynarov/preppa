using System.Collections;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Api.Customers;
using Preppa.Api.Tests.Customers;
using Preppa.Domain;

namespace Preppa.Api.Tests;

/// <summary>
/// Bodies none of our clients send: null in a list in place of an order line, a dish or an id, and a NUL character in a
/// text (PostgreSQL cannot store it). One rule in the API's JSON options makes each of them 400, never 500.
/// </summary>
public sealed class MalformedRequestTests(ApiPostgresFixture fixture)
{
    private static readonly object?[] OneNull = [null];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private JsonSerializerOptions Json => CustomerApi.Json(fixture.Services);

    [Fact]
    public async Task NullInAList_Returns400_ForTheCookAndTheCustomer()
    {
        var (world, order, cook, customer) = await WorldAsync();
        using var ownsCook = cook;
        using var ownsCustomer = customer;
        var tomorrow = TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(1);
        var draft = await CustomerApi.ReadAsync<MenuResponse>(fixture.Services, await cook.PostAsJsonAsync("/api/cook/menus", new
        {
            date = tomorrow, deadline = "11:00", items = new[] { new { dishId = world.PlovDishId, price = 30_000 } },
        }, Ct));

        await AssertBadRequestsAsync(
            (cook, HttpMethod.Post, "/api/cook/menus", new { date = tomorrow.AddDays(1), deadline = "11:00", items = OneNull }),
            (cook, HttpMethod.Put, $"/api/cook/menus/{draft.Id}", new { date = tomorrow, deadline = "11:00", items = OneNull }),
            (cook, HttpMethod.Post, $"/api/cook/menus/{draft.Id}/publish", new { groupIds = OneNull }),
            (cook, HttpMethod.Post, $"/api/cook/menus/{draft.Id}/items", new { dishId = world.SaladDishId, price = 12_000, bonusIds = OneNull }),
            (cook, HttpMethod.Post, "/api/cook/sets", new { name = "Set", price = 40_000, items = OneNull }),
            (cook, HttpMethod.Put, $"/api/cook/sets/{world.SetId}", new { name = "Set", price = 40_000, items = OneNull }),
            (cook, HttpMethod.Put, $"/api/cook/groups/{world.GroupId}", new { language = "uz", addressIds = OneNull }),
            (cook, HttpMethod.Post, $"/api/cook/menus/{world.MenuId}/courier-links", new { courierName = "Ali", addressIds = OneNull }),
            (cook, HttpMethod.Post, $"/api/cook/menus/{world.MenuId}/orders", new
            {
                clientRequestId = Guid.NewGuid(), cookCustomerId = order.CustomerId, addressId = world.AddressId, items = OneNull, paymentMethod = "cash",
            }),
            (cook, HttpMethod.Put, $"/api/cook/orders/{order.Id}", new { addressId = world.AddressId, items = OneNull, paymentMethod = "cash" }),
            (customer, HttpMethod.Post, $"/api/customer/menus/{world.MenuId}/orders", new { clientRequestId = Guid.NewGuid(), items = OneNull, paymentMethod = "cash" }),
            (customer, HttpMethod.Put, $"/api/customer/orders/{order.Id}", new { items = OneNull, paymentMethod = "cash" }));
    }

    [Fact]
    public async Task NulCharacterInAText_Returns400_ForTheCookAndTheCustomer()
    {
        const string text = "Osh\0";
        var (world, order, cook, customer) = await WorldAsync();
        using var ownsCook = cook;
        using var ownsCustomer = customer;
        var lines = new[] { new { menuItemId = world.SaladItemId, qty = 1 } };

        await AssertBadRequestsAsync(
            (cook, HttpMethod.Post, "/api/cook/dishes", new { name = text, category = "second_course", price = 30_000 }),
            (cook, HttpMethod.Post, "/api/cook/dishes", new { name = "Osh", description = text, category = "second_course", price = 30_000 }),
            (cook, HttpMethod.Post, "/api/cook/sets", new { name = text, price = 40_000, items = new[] { new { dishId = world.PlovDishId, qty = 2 } } }),
            (cook, HttpMethod.Post, "/api/cook/bonuses", new { name = text }),
            (cook, HttpMethod.Post, "/api/cook/customers", new { name = text, phone = "90 555 44 33" }),
            (cook, HttpMethod.Post, "/api/cook/addresses", new { name = text, lat = 41.3, lng = 69.2 }),
            (cook, HttpMethod.Put, $"/api/cook/orders/{order.Id}", new { addressId = world.AddressId, items = lines, paymentMethod = "cash", comment = text }),
            (customer, HttpMethod.Put, $"/api/customer/orders/{order.Id}", new { items = lines, paymentMethod = "cash", comment = text }),
            (customer, HttpMethod.Patch, "/api/customer/profile", new { firstName = text }),
            (customer, HttpMethod.Post, "/api/customer/addresses", CustomerApi.AddressBody(name: text)));
    }

    /// <summary>The customer search is a text in the query: a NUL there is as bad as in a body, a typed "%00" is not one.</summary>
    [Fact]
    public async Task NulCharacterInTheQuery_Returns400()
    {
        var world = await CustomerApi.SeedWorldAsync(fixture.Services);
        using var cook = fixture.CreateClient(CustomerApi.CookToken(fixture.Services, world.Cook));

        using var refused = await cook.GetAsync("/api/cook/customers?query=Osh%00", Ct);
        using var typed = await cook.GetAsync("/api/cook/customers?query=100%2500", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("application/problem+json", refused.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.OK, typed.StatusCode);
    }

    /// <summary>Every body of every endpoint, so a new request type is covered as it is written.</summary>
    [Fact]
    public void EveryRequestType_RefusesNullInItsLists_AndNulInItsTexts()
    {
        var types = fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Select(endpoint => endpoint.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType)
            .OfType<Type>()
            .Where(type => type.Assembly == typeof(MenuRequest).Assembly)
            .ToHashSet();
        Assert.Superset(new HashSet<Type> { typeof(MenuRequest), typeof(SetRequest), typeof(CustomerPlaceOrderRequest) }, types);

        var checkedLists = new List<string>();
        foreach (var type in types)
        {
            Assert.NotNull(JsonSerializer.Deserialize("{}", type, Json)); // nothing else about the short body is refused
            Check(type, body => body, type.Name);
        }

        Assert.Contains("MenuRequest.items", checkedLists);
        Assert.Contains("MenuRequest.items.bonusIds", checkedLists);
        Assert.Contains("CustomerPlaceOrderRequest.items", checkedLists);

        void Check(Type type, Func<string, string> wrap, string path)
        {
            foreach (var property in type.GetProperties())
            {
                var name = JsonNamingPolicy.CamelCase.ConvertName(property.Name);
                if (property.PropertyType == typeof(string))
                {
                    AssertRefused($$"""{"{{name}}":"a\u0000b"}""", $"{path}.{name}");
                }
                else if (typeof(IEnumerable).IsAssignableFrom(property.PropertyType))
                {
                    AssertRefused($$"""{"{{name}}":[null]}""", $"{path}.{name}");
                    checkedLists.Add($"{path}.{name}");
                    var element = property.PropertyType.GetElementType() ?? property.PropertyType.GetGenericArguments().Single();
                    if (element.Assembly == typeof(MenuRequest).Assembly)
                    {
                        Check(element, inner => wrap($$"""{"{{name}}":[{{inner}}]}"""), $"{path}.{name}");
                    }
                }
            }

            void AssertRefused(string body, string what) =>
                Assert.True(Record.Exception(() => JsonSerializer.Deserialize(wrap(body), RootOf(path), Json)) is JsonException, $"{what} was accepted.");
        }

        Type RootOf(string path) => types.Single(type => type.Name == path.Split('.')[0]);
    }

    /// <summary>What the rule must leave alone: null for a whole optional field, an empty list, a number where a text is asked.</summary>
    [Fact]
    public void OrdinaryBodies_AreReadAsBefore()
    {
        var order = JsonSerializer.Deserialize<CustomerPlaceOrderRequest>(
            """{"items":[{"menuItemId":7,"qty":2}],"paymentMethod":"card","comment":"Piyozsiz \"iltimos\" 🙂","group":null}""", Json)!;
        Assert.Equal((7, 2), (Assert.Single(order.Items!).MenuItemId, order.Items![0].Qty));
        Assert.Equal(("Piyozsiz \"iltimos\" 🙂", null), (order.Comment, order.Group));
        Assert.Null(JsonSerializer.Deserialize<CustomerPlaceOrderRequest>("""{"items":null}""", Json)!.Items);
        Assert.Empty(JsonSerializer.Deserialize<CustomerPlaceOrderRequest>("""{"items":[]}""", Json)!.Items!);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CustomerPlaceOrderRequest>("""{"comment":5}""", Json));
        Assert.Equal("""{"a\"b":"x\"y"}""", JsonSerializer.Serialize(new Dictionary<string, string> { ["a\"b"] = "x\"y" }, Json));
    }

    private sealed record PlacedOrder(long Id, long CustomerId);

    /// <summary>A cook with an open menu, a customer with an order on it, and both clients.</summary>
    private async Task<(CustomerWorld World, PlacedOrder Order, HttpClient Cook, HttpClient Customer)> WorldAsync()
    {
        var world = await CustomerApi.SeedWorldAsync(fixture.Services);
        var person = await CustomerApi.CustomerAsync(fixture.Services, world);
        var cook = fixture.CreateClient(CustomerApi.CookToken(fixture.Services, world.Cook));
        var customer = fixture.CreateClient(person.Token);
        using var placed = await CustomerApi.PlaceAsync(customer, world.MenuId, CustomerApi.OrderBody(lines: (world.PlovItemId, 1)));
        var order = await CustomerApi.ReadAsync<CustomerOrderResponse>(fixture.Services, placed);
        return (world, new PlacedOrder(order.Id, person.ProfileId!.Value), cook, customer);
    }

    private async Task AssertBadRequestsAsync(params (HttpClient Client, HttpMethod Method, string Path, object Body)[] requests)
    {
        var wrong = new List<string>();
        foreach (var (client, method, path, body) in requests)
        {
            using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body, body.GetType(), options: JsonSerializerOptions.Web) };
            using var response = await client.SendAsync(request, Ct);
            if (response.StatusCode != HttpStatusCode.BadRequest)
            {
                wrong.Add($"{method} {path}: {(int)response.StatusCode}");
            }
        }

        Assert.Empty(wrong);
    }
}
