using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Customers;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Customers;

/// <summary>
/// SPEC "Manzillar va xarita" → "Mijoz manzili qanday tanlanadi": the customer's own (personal) addresses, the
/// default one, and which address an order may go to. Acceptance Q1–Q3 and Q5 (API side).
/// </summary>
public sealed class CustomerAddressTests(ApiPostgresFixture fixture)
{
    private const long CookDefaultFee = 4_000;

    private static CancellationToken Ct => CustomerApi.Ct;

    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task Create_NeedsAPoint_FirstOneBecomesTheDefault_PricedAtTheCooksDefaultFee()
    {
        var world = await WorldAsync();
        var customer = await CustomerApi.CustomerAsync(Services, world, withAddress: false);
        using var client = fixture.CreateClient(customer.Token);

        using var noPoint = await client.PostAsJsonAsync("/api/customer/addresses", CustomerApi.AddressBody(lat: null, lng: null), Ct);
        using var halfPoint = await client.PostAsJsonAsync("/api/customer/addresses", CustomerApi.AddressBody(lng: null), Ct);
        using var noName = await client.PostAsJsonAsync("/api/customer/addresses", CustomerApi.AddressBody(name: " "), Ct);
        await CustomerApi.AssertProblemAsync(noPoint, HttpStatusCode.BadRequest, "address_point_required");
        await CustomerApi.AssertProblemAsync(halfPoint, HttpStatusCode.BadRequest, "address_point_invalid");
        Assert.Equal(HttpStatusCode.BadRequest, noName.StatusCode);

        using var created = await client.PostAsJsonAsync("/api/customer/addresses", CustomerApi.AddressBody(), Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var home = await CustomerApi.ReadAsync<CustomerAddressResponse>(Services, created);
        Assert.Equal(
            new CustomerAddressResponse(home.Id, AddressKind.Personal, "Uy", 41.2995, 69.2401, "Chilonzor 9", "2", "4", "12", "Korzinka yonida", "Domofon 12", CookDefaultFee, IsDefault: true, HasBonuses: false),
            home);

        var work = await CustomerApi.AddAddressAsync(Services, client, "Ish");
        Assert.False(work.IsDefault);
        var me = await CustomerApi.GetAsync<CustomerMeResponse>(Services, client, "/api/customer/me");
        Assert.Equal(home.Id, me.Profile!.Address!.Id);
    }

    [Fact]
    public async Task HasBonuses_OnlyASharedAddressWithAnActiveRule_ForTheCartsBonusNote()
    {
        var world = await WorldAsync();
        var customer = await CustomerApi.CustomerAsync(Services, world); // default: the first group's shared address
        using var client = fixture.CreateClient(customer.Token);
        var home = await CustomerApi.AddAddressAsync(Services, client, "Uy");
        Assert.False(home.HasBonuses); // a personal address has no bonuses

        var before = await CustomerApi.GetAsync<List<CustomerAddressResponse>>(Services, client, $"/api/customer/addresses?group={world.GroupRef}");
        Assert.All(before, address => Assert.False(address.HasBonuses)); // no rule yet

        await using (var scope = Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            db.BonusRules.Add(new BonusRule { CookId = world.Cook.CookId, AddressId = world.AddressId, Type = BonusType.FreeDelivery, Threshold = 10 });
            db.BonusRules.Add(new BonusRule { CookId = world.Cook.CookId, AddressId = world.OtherGroupAddressId, Type = BonusType.Gift, Threshold = 5, Value = """{"gift": "Kompot"}""", Active = false });
            await db.SaveChangesAsync(Ct);
        }

        var list = await CustomerApi.GetAsync<List<CustomerAddressResponse>>(Services, client, $"/api/customer/addresses?group={world.GroupRef}");
        Assert.True(list.Single(address => address.Id == world.AddressId).HasBonuses);
        Assert.False(list.Single(address => address.Id == home.Id).HasBonuses);
        var other = await CustomerApi.GetAsync<List<CustomerAddressResponse>>(Services, client, $"/api/customer/addresses?group={world.OtherGroupRef}");
        Assert.False(other.Single(address => address.Id == world.OtherGroupAddressId).HasBonuses); // its only rule is inactive
        var me = await CustomerApi.GetAsync<CustomerMeResponse>(Services, client, "/api/customer/me");
        Assert.True(me.Profile!.Address!.HasBonuses);
    }

    [Fact]
    public async Task Create_SameClientRequestIdTwice_OneAddress()
    {
        var world = await WorldAsync();
        var customer = await CustomerApi.CustomerAsync(Services, world, withAddress: false);
        using var client = fixture.CreateClient(customer.Token);
        var requestId = Guid.NewGuid();

        using var first = await client.PostAsJsonAsync("/api/customer/addresses", CustomerApi.AddressBody(requestId: requestId), Ct);
        using var second = await client.PostAsJsonAsync("/api/customer/addresses", CustomerApi.AddressBody(requestId: requestId), Ct);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (first.StatusCode, second.StatusCode));
        Assert.Equal(
            (await CustomerApi.ReadAsync<CustomerAddressResponse>(Services, first)).Id,
            (await CustomerApi.ReadAsync<CustomerAddressResponse>(Services, second)).Id);
        Assert.Equal(1, await PersonalCountAsync(customer.ProfileId!.Value));
    }

    [Fact]
    public async Task List_OwnPersonalDefaultSharedAndTheSignedGroups_NeverAnotherCustomersOrTheWholeList()
    {
        var world = await WorldAsync();
        var customer = await CustomerApi.CustomerAsync(Services, world); // default: the first group's shared address
        var neighbour = await CustomerApi.CustomerAsync(Services, world, firstName: "Qo'shni");
        using var client = fixture.CreateClient(customer.Token);
        using var neighbourClient = fixture.CreateClient(neighbour.Token);
        var home = await CustomerApi.AddAddressAsync(Services, client, "Uy");
        await CustomerApi.AddAddressAsync(Services, neighbourClient, "Qo'shnining uyi");

        var withoutGroup = await CustomerApi.GetAsync<List<CustomerAddressResponse>>(Services, client, "/api/customer/addresses");
        var fromOtherGroup = await CustomerApi.GetAsync<List<CustomerAddressResponse>>(Services, client, $"/api/customer/addresses?group={world.OtherGroupRef}");

        Assert.Equal([(world.AddressId, true), (home.Id, false)], withoutGroup.Select(address => (address.Id, address.IsDefault)));
        Assert.Equal(
            new[] { world.AddressId, world.OtherGroupAddressId, home.Id }.Order(),
            fromOtherGroup.Select(address => address.Id).Order());
        Assert.DoesNotContain(fromOtherGroup, address => address.Name == "Qo'shnining uyi");
    }

    [Fact]
    public async Task Update_And_Deactivate_OwnAddress_TheDefaultIsCleared_AndNoNewOrderGoesThere()
    {
        var world = await WorldAsync();
        var customer = await CustomerApi.CustomerAsync(Services, world, withAddress: false);
        using var client = fixture.CreateClient(customer.Token);
        var home = await CustomerApi.AddAddressAsync(Services, client);

        using var updated = await client.PutAsJsonAsync($"/api/customer/addresses/{home.Id}", CustomerApi.AddressBody("Uyim", text: "Chilonzor 10"), Ct);
        var changed = await CustomerApi.ReadAsync<CustomerAddressResponse>(Services, updated);
        Assert.Equal(("Uyim", "Chilonzor 10"), (changed.Name, changed.AddressText));
        using var withoutPoint = await client.PutAsJsonAsync($"/api/customer/addresses/{home.Id}", CustomerApi.AddressBody(lat: null, lng: null), Ct);
        await CustomerApi.AssertProblemAsync(withoutPoint, HttpStatusCode.BadRequest, "address_point_required");

        using var deactivated = await client.PostAsJsonAsync($"/api/customer/addresses/{home.Id}/deactivate", new { }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, deactivated.StatusCode);
        var me = await CustomerApi.GetAsync<CustomerMeResponse>(Services, client, "/api/customer/me");
        Assert.Null(me.Profile!.Address);
        Assert.Empty(await CustomerApi.GetAsync<List<CustomerAddressResponse>>(Services, client, "/api/customer/addresses"));

        using var order = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBodyTo(home.Id, null, lines: [(world.PlovItemId, 1)]));
        await CustomerApi.AssertProblemAsync(order, HttpStatusCode.NotFound, "address_not_found");
        using var again = await client.PutAsJsonAsync($"/api/customer/addresses/{home.Id}", CustomerApi.AddressBody(), Ct);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    [Fact]
    public async Task Order_ToAPersonalAddress_ToTheDefault_OrToTheSignedGroupsSharedAddress()
    {
        var world = await WorldAsync();
        var customer = await CustomerApi.CustomerAsync(Services, world, withAddress: false);
        using var client = fixture.CreateClient(customer.Token);

        using var noAddress = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));
        await CustomerApi.AssertProblemAsync(noAddress, HttpStatusCode.Conflict, "address_required");

        // A shared address of another group, without (or with the wrong) group ref: as if it did not exist.
        using var notMine = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBodyTo(world.OtherGroupAddressId, world.GroupRef, lines: [(world.PlovItemId, 1)]));
        await CustomerApi.AssertProblemAsync(notMine, HttpStatusCode.NotFound, "address_not_found");

        var home = await CustomerApi.AddAddressAsync(Services, client);
        using var toHome = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));
        var placed = (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, toHome)).Order;
        Assert.Equal((home.Id, "Uy", CookDefaultFee), (placed.AddressId, placed.AddressName, placed.DeliveryFee));
        Assert.Equal(("Chilonzor 9", "12"), (placed.Address.AddressText, placed.Address.Apartment));

        // Moving the order to the other group's address, opened from that group.
        using var moved = await client.PutAsJsonAsync(
            $"/api/customer/orders/{placed.Id}",
            new { items = new[] { new { menuItemId = world.PlovItemId, qty = 1 } }, paymentMethod = "cash", addressId = world.OtherGroupAddressId, group = world.OtherGroupRef },
            Ct);
        var changed = (await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(Services, moved)).Order;
        Assert.Equal((world.OtherGroupAddressId, "Bank Markaziy", 5_000L), (changed.AddressId, changed.AddressName, changed.DeliveryFee));
    }

    [Fact]
    public async Task DefaultAddress_OwnPersonalOrTheSignedGroups_NotAnotherCustomers()
    {
        var world = await WorldAsync();
        var customer = await CustomerApi.CustomerAsync(Services, world);
        var neighbour = await CustomerApi.CustomerAsync(Services, world, firstName: "Qo'shni");
        using var client = fixture.CreateClient(customer.Token);
        using var neighbourClient = fixture.CreateClient(neighbour.Token);
        var neighbours = await CustomerApi.AddAddressAsync(Services, neighbourClient);
        var home = await CustomerApi.AddAddressAsync(Services, client);

        using var own = await client.PatchAsJsonAsync("/api/customer/profile", new { addressId = home.Id }, Ct);
        Assert.Equal(home.Id, (await CustomerApi.ReadAsync<CustomerMeResponse>(Services, own)).Profile!.Address!.Id);
        using var foreign = await client.PatchAsJsonAsync("/api/customer/profile", new { addressId = neighbours.Id }, Ct);
        await CustomerApi.AssertProblemAsync(foreign, HttpStatusCode.BadRequest, "address_not_in_group");
    }

    private async Task<CustomerWorld> WorldAsync()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Cooks.IgnoreQueryFilters()
            .Where(cook => cook.Id == world.Cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(cook => cook.DefaultDeliveryFee, CookDefaultFee), Ct);
        return world;
    }

    private async Task<int> PersonalCountAsync(long profileId)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Addresses.IgnoreQueryFilters()
            .CountAsync(address => address.CookCustomerId == profileId, Ct);
    }
}
