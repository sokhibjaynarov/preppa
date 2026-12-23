using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Preppa.Api.Courier;
using Preppa.Api.Tests.Customers;
using Preppa.Domain.Cooks;
using Preppa.Domain.Orders;
using Preppa.Domain.Users;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Courier;

/// <summary>
/// Step 13, the courier page (SPEC "Kuryer" 3 and its last paragraph): only the link's stops; at a shared address the
/// contact person's phone and never a customer's, at a personal one its owner's; no comment, price, balance or
/// card; the fields are a fixed whitelist.
/// </summary>
public sealed class CourierPageTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task Page_ShowsOnlyTheLinksStops_WithThePhoneRule()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (_, token) = await world.LinkAsync(Services, world.ItParkId, world.BoburHomeId);
        using var client = CourierWorld.Client(fixture, token);

        var page = (await client.GetFromJsonAsync<CourierPageResponse>("/api/courier/page", CourierWorld.Json(Services), Ct))!;

        Assert.Equal("Jasur", page.CourierName);
        Assert.Equal(Language.Uz, page.Language);
        Assert.False(page.Started);
        Assert.Equal([world.ItParkId, world.BoburHomeId], page.Stops.Select(stop => stop.AddressId));

        var itPark = page.Stops[0];
        Assert.Equal((AddressKind.Shared, "IT Park", CustomerApi.AddressContactName, CustomerApi.AddressContactPhone), (itPark.Kind, itPark.Name, itPark.ContactName, itPark.Phone));
        Assert.Equal((41.3111, 69.2797, "3-qavat"), (itPark.Lat!.Value, itPark.Lng!.Value, itPark.Floor));
        var dilnoza = Assert.Single(itPark.Orders, order => order.Id == world.DilnozaOrder);
        var dilnozaTotal = await CourierWorld.WithDbAsync(Services, world.CookId, db => Task.FromResult(db.Orders.Single(order => order.Id == world.DilnozaOrder).Total));
        Assert.Equal(("Dilnoza", true, dilnozaTotal, (long?)null, OrderStatus.Preparing), (dilnoza.CustomerName, dilnoza.Cash, dilnoza.Remaining, dilnoza.Marked, dilnoza.Status));
        Assert.Equal([("Plov", 1)], dilnoza.Lines.Select(line => (line.Name, line.Qty)));
        var sardor = Assert.Single(itPark.Orders, order => order.Id == world.SardorOrder);
        Assert.Equal((false, 0L), (sardor.Cash, sardor.Remaining));
        Assert.Equal(dilnozaTotal, itPark.Cash);

        var home = page.Stops[1];
        Assert.Equal((AddressKind.Personal, "Bobur", await world.PhoneAsync(Services, world.Bobur), CourierWorld.HomeText),
            (home.Kind, home.ContactName, home.Phone, home.AddressText));
        Assert.Equal([("Plov", 2)], Assert.Single(home.Orders).Lines.Select(line => (line.Name, line.Qty)));
    }

    [Fact]
    public async Task Page_LeavesOutTaxiOrders_TheCookSendsThemByTaxi()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        await CourierWorld.WithDbAsync(Services, world.CookId, db => db.Orders.Where(order => order.Id == world.SardorOrder)
            .ExecuteUpdateAsync(set => set.SetProperty(order => order.Fulfillment, OrderFulfillment.Taxi), Ct));
        var (_, token) = await world.LinkAsync(Services, world.ItParkId);
        using var client = CourierWorld.Client(fixture, token);

        var page = (await client.GetFromJsonAsync<CourierPageResponse>("/api/courier/page", CourierWorld.Json(Services), Ct))!;

        Assert.Equal([world.DilnozaOrder], Assert.Single(page.Stops).Orders.Select(order => order.Id));
    }

    [Fact]
    public async Task Page_RawJson_HasNoCanary()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (_, itPark) = await world.LinkAsync(Services, world.ItParkId);
        var (_, bank) = await world.LinkAsync(Services, world.BankId);

        using var itParkClient = CourierWorld.Client(fixture, itPark);
        var json = await itParkClient.GetStringAsync("/api/courier/page", Ct);
        string[] never =
        [
            CourierWorld.Comment, CourierWorld.FakeCard, CourierWorld.HomeText, "Bank Markaziy", "Kamola", "Bobur",
            await world.PhoneAsync(Services, world.Dilnoza), await world.PhoneAsync(Services, world.Sardor),
            await world.PhoneAsync(Services, world.Kamola), await world.PhoneAsync(Services, world.Bobur),
            "\"comment\"", "\"gift", "\"total\"", "\"price\"", "\"deliveryFee\"", "\"balance\"", "\"debt\"", "\"paymentMethod\"", "\"card",
        ];
        foreach (var canary in never)
        {
            Assert.DoesNotContain(canary, json, StringComparison.OrdinalIgnoreCase);
        }

        using var bankClient = CourierWorld.Client(fixture, bank);
        var bankJson = await bankClient.GetStringAsync("/api/courier/page", Ct);
        Assert.Contains("Kamola", bankJson);
        foreach (var canary in new[] { "IT Park", "Dilnoza", "Sardor", "Bobur", CourierWorld.HomeText })
        {
            Assert.DoesNotContain(canary, bankJson);
        }
    }

    /// <summary>A new field on the courier page is a privacy decision: it must be added here on purpose.</summary>
    [Fact]
    public void ResponseFields_AreTheWhitelist()
    {
        static string[] Fields(Type type) => [.. type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => property.Name).Order(StringComparer.Ordinal)];

        Assert.Equal(["CookName", "CourierName", "ExpiresAt", "Language", "MenuDate", "Started", "Stops"], Fields(typeof(CourierPageResponse)));
        Assert.Equal(
            ["AddressId", "AddressText", "Apartment", "Cash", "ContactName", "Entrance", "Floor", "Kind", "Landmark", "Lat", "Lng", "Name", "Note", "Orders", "Phone"],
            Fields(typeof(CourierStopResponse)));
        Assert.Equal(["Cash", "CustomerName", "Id", "Lines", "Marked", "Remaining", "Status"], Fields(typeof(CourierOrderResponse)));
        Assert.Equal(["Name", "Qty"], Fields(typeof(CourierLineResponse)));
    }

    /// <summary>A shared address with no contact phone, a personal one whose owner has none: no phone, no call button.</summary>
    [Fact]
    public async Task MissingPhones_AreNull()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        await CourierWorld.WithDbAsync(Services, world.CookId, async db =>
        {
            await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ExecuteUpdateAsync(
                db.Users.Where(user => user.Id == world.Bobur.UserId), set => set.SetProperty(user => user.Phone, (string?)null), Ct);
            var orders = db.Orders.Where(order => order.AddressId == world.ItParkId).ToList();
            foreach (var order in orders)
            {
                order.AddressSnapshot = order.AddressSnapshot.Replace(CustomerApi.AddressContactPhone, "", StringComparison.Ordinal);
            }

            return await db.SaveChangesAsync(Ct);
        });
        var (_, token) = await world.LinkAsync(Services, world.ItParkId, world.BoburHomeId);
        using var client = CourierWorld.Client(fixture, token);

        var page = (await client.GetFromJsonAsync<CourierPageResponse>("/api/courier/page", CourierWorld.Json(Services), Ct))!;

        Assert.All(page.Stops, stop => Assert.Null(stop.Phone));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/courier/page", Ct)).StatusCode);
    }
}
