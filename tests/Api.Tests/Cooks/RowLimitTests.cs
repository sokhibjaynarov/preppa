using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Api.Customers;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Tests.Cooks;

/// <summary>
/// SPEC "Boshqa qoidalar": most dishes, sets and addresses one cook can have, and personal addresses of one customer.
/// Archived ones do not count towards the limit of the active ones but have a higher limit of their own.
/// </summary>
public sealed class RowLimitTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("dishes", 500, "dish_limit")]
    [InlineData("sets", 200, "set_limit")]
    [InlineData("addresses", 300, "address_limit")]
    public async Task Catalog_OneMoreThanTheLimit_Is409_UntilOneIsArchived(string catalog, int limit, string code)
    {
        using var api = await CookApi.CreateAsync(fixture);
        using var neighbour = await CookApi.CreateAsync(fixture);
        var dishId = await SeedDishForSetsAsync(api, catalog);
        await SeedAsync(api.Cook.CookId, catalog, limit - 1, archived: false);
        var archivedId = (await SeedAsync(api.Cook.CookId, catalog, 3, archived: true))[0];

        var requestId = Guid.NewGuid();
        using var last = await CreateAsync(api, catalog, dishId, requestId);
        using var repeated = await CreateAsync(api, catalog, dishId, requestId);
        using var over = await CreateAsync(api, catalog, dishId);
        using var restore = await api.Client.PostAsJsonAsync($"/api/cook/{catalog}/{archivedId}/restore", new { }, Ct);
        using var others = await CreateAsync(neighbour, catalog, await SeedDishForSetsAsync(neighbour, catalog));

        // Its answer lost, the last one there is room for is not refused as one too many when it is sent again.
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (last.StatusCode, repeated.StatusCode));
        await CustomerApi.AssertProblemAsync(over, HttpStatusCode.Conflict, code);
        await CustomerApi.AssertProblemAsync(restore, HttpStatusCode.Conflict, code);
        Assert.Equal(HttpStatusCode.Created, others.StatusCode);

        // An active one can still be saved and "restored" (a double tap); archiving one makes room for the next.
        var activeId = (await last.Content.ReadFromJsonAsync<IdOnly>(CookApi.Json, Ct))!.Id;
        using var edit = await api.Client.PutAsJsonAsync($"/api/cook/{catalog}/{activeId}", Body(catalog, dishId), CookApi.Json, Ct);
        using var again = await api.Client.PostAsJsonAsync($"/api/cook/{catalog}/{activeId}/restore", new { }, Ct);
        using var archive = await api.Client.PostAsJsonAsync($"/api/cook/{catalog}/{activeId}/archive", new { }, Ct);
        using var restored = await api.Client.PostAsJsonAsync($"/api/cook/{catalog}/{archivedId}/restore", new { }, Ct);
        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK],
            [edit.StatusCode, again.StatusCode, archive.StatusCode, restored.StatusCode]);
    }

    /// <summary>The table does not grow without end: archived rows count too, and the way on is to restore one of them.</summary>
    [Theory]
    [InlineData("dishes", 2500)]
    [InlineData("sets", 1000)]
    [InlineData("addresses", 1500)]
    public async Task Catalog_WithAFullArchive_TakesNoNewOne_ButGivesOldOnesBack(string catalog, int limit)
    {
        using var api = await CookApi.CreateAsync(fixture);
        var dishId = await SeedDishForSetsAsync(api, catalog);
        var archived = await SeedAsync(api.Cook.CookId, catalog, limit - 1, archived: true);

        using var last = await CreateAsync(api, catalog, dishId);
        using var over = await CreateAsync(api, catalog, dishId);
        using var restore = await api.Client.PostAsJsonAsync($"/api/cook/{catalog}/{archived[0]}/restore", new { }, Ct);

        Assert.Equal(HttpStatusCode.Created, last.StatusCode);
        await CustomerApi.AssertProblemAsync(over, HttpStatusCode.Conflict, "archive_full");
        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
    }

    [Fact]
    public async Task CustomersOwnAddresses_The21stIs409_ARepeatedSaveIsNot_AndOthersDoNotCount()
    {
        var world = await CustomerApi.SeedWorldAsync(fixture.Services);
        var customer = await CustomerApi.CustomerAsync(fixture.Services, world);
        var neighbour = await CustomerApi.CustomerAsync(fixture.Services, world, firstName: "Qo'shni");
        await SeedPersonalAsync(world.Cook.CookId, neighbour.ProfileId!.Value, 15, active: true);
        await SeedPersonalAsync(world.Cook.CookId, customer.ProfileId!.Value, 19, active: true);
        await SeedPersonalAsync(world.Cook.CookId, customer.ProfileId!.Value, 5, active: false);
        using var client = fixture.CreateClient(customer.Token);
        var requestId = Guid.NewGuid();

        using var twentieth = await client.PostAsJsonAsync("/api/customer/addresses", CustomerApi.AddressBody(requestId: requestId), Ct);
        using var repeated = await client.PostAsJsonAsync("/api/customer/addresses", CustomerApi.AddressBody(requestId: requestId), Ct);
        using var over = await client.PostAsJsonAsync("/api/customer/addresses", CustomerApi.AddressBody(), Ct);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (twentieth.StatusCode, repeated.StatusCode));
        await CustomerApi.AssertProblemAsync(over, HttpStatusCode.Conflict, "personal_address_limit");

        var id = (await CustomerApi.ReadAsync<CustomerAddressResponse>(fixture.Services, twentieth)).Id;
        using var edited = await client.PutAsJsonAsync($"/api/customer/addresses/{id}", CustomerApi.AddressBody("Uyim"), Ct);
        using var deleted = await client.PostAsJsonAsync($"/api/customer/addresses/{id}/deactivate", new { }, Ct);
        using var next = await client.PostAsJsonAsync("/api/customer/addresses", CustomerApi.AddressBody(), Ct);
        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.NoContent, HttpStatusCode.Created], [edited.StatusCode, deleted.StatusCode, next.StatusCode]);
    }

    [Fact]
    public async Task CustomersOwnAddresses_DeletedOnesCountTowards200()
    {
        var world = await CustomerApi.SeedWorldAsync(fixture.Services);
        var customer = await CustomerApi.CustomerAsync(fixture.Services, world);
        await SeedPersonalAsync(world.Cook.CookId, customer.ProfileId!.Value, 199, active: false);
        using var client = fixture.CreateClient(customer.Token);

        using var last = await client.PostAsJsonAsync("/api/customer/addresses", CustomerApi.AddressBody(), Ct);
        using var over = await client.PostAsJsonAsync("/api/customer/addresses", CustomerApi.AddressBody(), Ct);

        Assert.Equal(HttpStatusCode.Created, last.StatusCode);
        await CustomerApi.AssertProblemAsync(over, HttpStatusCode.Conflict, "address_history_full");
    }

    [Theory]
    [InlineData(19, 0)]
    [InlineData(0, 199)]
    public async Task PhoneCustomersAddresses_HaveTheSameLimits_WithATextForTheCook(int active, int deleted)
    {
        using var api = await CookApi.CreateAsync(fixture);
        var customer = await api.PostAsync<CookCustomerResponse>("/api/cook/customers", new { name = "Malika", phone = ApiSeed.NextPhone() });
        await SeedPersonalAsync(api.Cook.CookId, customer.Id, active, active: true);
        await SeedPersonalAsync(api.Cook.CookId, customer.Id, deleted, active: false);
        var path = $"/api/cook/customers/{customer.Id}/addresses";
        var clientRequestId = Guid.NewGuid();

        using var last = await api.Client.PostAsJsonAsync(path, new { name = "Uy", addressText = "Chilonzor 5", clientRequestId }, Ct);
        using var repeated = await api.Client.PostAsJsonAsync(path, new { name = "Uy", addressText = "Chilonzor 5", clientRequestId }, Ct);
        using var over = await api.Client.PostAsJsonAsync(path, new { name = "Ish", addressText = "Chilonzor 6" }, Ct);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (last.StatusCode, repeated.StatusCode));
        await CustomerApi.AssertProblemAsync(over, HttpStatusCode.Conflict, "customer_address_limit");
    }

    /// <summary>Personal addresses belong to the customers: they take nothing from the cook's own 300.</summary>
    [Fact]
    public async Task PersonalAddresses_DoNotCountAsTheCooks()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var customer = await api.PostAsync<CookCustomerResponse>("/api/cook/customers", new { name = "Malika", phone = ApiSeed.NextPhone() });
        await SeedPersonalAsync(api.Cook.CookId, customer.Id, 20, active: true);
        await SeedAsync(api.Cook.CookId, "addresses", 299, archived: false);

        using var last = await CreateAsync(api, "addresses", dishId: 0);

        Assert.Equal(HttpStatusCode.Created, last.StatusCode);
    }

    private static object Body(string catalog, long dishId, Guid? clientRequestId = null) => catalog switch
    {
        "dishes" => new { name = "Plov", category = "second_course", price = 30_000, clientRequestId },
        "sets" => new { name = "Tushlik", price = 40_000, items = new[] { new { dishId, qty = 2 } }, clientRequestId },
        _ => new { name = "IT Park", lat = 41.34, lng = 69.33, clientRequestId },
    };

    private static Task<HttpResponseMessage> CreateAsync(CookApi api, string catalog, long dishId, Guid? clientRequestId = null) =>
        api.Client.PostAsJsonAsync($"/api/cook/{catalog}", Body(catalog, dishId, clientRequestId), CookApi.Json, Ct);

    /// <summary>A set needs a dish; the other catalogs' tests count rows of their own, so they get none.</summary>
    private async Task<long> SeedDishForSetsAsync(CookApi api, string catalog) =>
        catalog == "sets" ? (await SeedAsync(api.Cook.CookId, "dishes", 1, archived: false))[0] : 0;

    private async Task<List<long>> SeedAsync(long cookId, string catalog, int count, bool archived)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        switch (catalog)
        {
            case "dishes":
                var dishes = Enumerable.Range(1, count).Select(i => new Dish { CookId = cookId, Name = $"Taom {i}", Price = 1_000, Archived = archived }).ToList();
                db.Dishes.AddRange(dishes);
                await db.SaveChangesAsync(Ct);
                return [.. dishes.Select(dish => dish.Id)];
            case "sets":
                var sets = Enumerable.Range(1, count).Select(i => new DishSet { CookId = cookId, Name = $"Set {i}", Price = 1_000, Archived = archived }).ToList();
                db.DishSets.AddRange(sets);
                await db.SaveChangesAsync(Ct);
                return [.. sets.Select(set => set.Id)];
            default:
                var addresses = Enumerable.Range(1, count)
                    .Select(i => new Address { CookId = cookId, Kind = AddressKind.Shared, Name = $"Bino {i}", Lat = 41.3, Lng = 69.2, Active = !archived }).ToList();
                db.Addresses.AddRange(addresses);
                await db.SaveChangesAsync(Ct);
                return [.. addresses.Select(address => address.Id)];
        }
    }

    private async Task SeedPersonalAsync(long cookId, long customerId, int count, bool active)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        db.Addresses.AddRange(Enumerable.Range(1, count).Select(i => new Address
        {
            CookId = cookId, Kind = AddressKind.Personal, CookCustomerId = customerId, Name = $"Uy {i}", Lat = 41.3, Lng = 69.2, Active = active,
        }));
        await db.SaveChangesAsync(Ct);
    }

    private sealed record IdOnly(long Id);
}
