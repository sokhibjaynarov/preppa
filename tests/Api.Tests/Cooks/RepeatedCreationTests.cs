using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Tests.Cooks;

/// <summary>
/// "Saqlash" of something new, whose answer was lost on the way: the form still stands there and the cook presses again.
/// The form's request id is the same, so nothing is made twice; the row of the first try gets what the form says now.
/// </summary>
public sealed class RepeatedCreationTests(ApiPostgresFixture fixture)
{
    private const string Dish = "dish";
    private const string Set = "set";
    private const string Shared = "shared address";
    private const string Personal = "phone customer's address";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Kinds => new() { Dish, Set, Shared, Personal };

    /// <summary>One form: where it is sent (its rows are listed there too), what it says, and its row as the first try leaves it.</summary>
    private sealed record Form(string Path, Func<string, Guid?, object> Body, Func<Guid, object> Row);

    private sealed record Row(long Id, string Name);

    private static async Task<Form> FormAsync(CookApi api, string kind)
    {
        var cookId = api.Cook.CookId;
        switch (kind)
        {
            case Dish:
                return new(
                    "/api/cook/dishes",
                    (name, id) => new { name, category = "salad", price = 8_000, clientRequestId = id },
                    id => new Dish { CookId = cookId, Name = "Birinchi", Price = 7_000, ClientRequestId = id });
            case Set:
                var palov = await SetEndpointsTests.DishAsync(api, "Palov", 35_000);
                return new(
                    "/api/cook/sets",
                    (name, id) => new { name, price = 60_000, items = new[] { new { dishId = palov.Id, qty = 2 } }, clientRequestId = id },
                    id => new DishSet { CookId = cookId, Name = "Birinchi", Price = 50_000, ClientRequestId = id });
            case Shared:
                return new(
                    "/api/cook/addresses",
                    (name, id) => new { name, lat = 41.34, lng = 69.33, clientRequestId = id },
                    id => new Address { CookId = cookId, Kind = AddressKind.Shared, Name = "Birinchi", Lat = 41.3, Lng = 69.2, ClientRequestId = id });
            default:
                var customer = await PhoneCustomerAsync(api);
                return new(
                    $"/api/cook/customers/{customer.Id}/addresses",
                    (name, id) => new { name, addressText = "Chilonzor 5", clientRequestId = id },
                    id => new Address
                    {
                        CookId = cookId, Kind = AddressKind.Personal, CookCustomerId = customer.Id, Name = "Birinchi", AddressText = "Chilonzor 5",
                        ClientRequestId = id,
                    });
        }
    }

    private static Task<CookCustomerResponse> PhoneCustomerAsync(CookApi api) =>
        api.PostAsync<CookCustomerResponse>("/api/cook/customers", new { name = "Malika", phone = ApiSeed.NextPhone() });

    private static Task<HttpResponseMessage> SendAsync(CookApi api, Form form, string name, Guid? requestId) =>
        api.Client.PostAsJsonAsync(form.Path, form.Body(name, requestId), CookApi.Json, Ct);

    private static async Task<Row> ReadAsync(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<Row>(CookApi.Json, Ct))!;

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task SentAgain_ChangesTheRowOfTheFirstTry(string kind)
    {
        using var api = await CookApi.CreateAsync(fixture);
        var form = await FormAsync(api, kind);
        var requestId = Guid.NewGuid();

        using var first = await SendAsync(api, form, "Birinchi", requestId);
        using var again = await SendAsync(api, form, "Birinchi", requestId);
        using var corrected = await SendAsync(api, form, "Tuzatilgan", requestId);

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.OK], [first.StatusCode, again.StatusCode, corrected.StatusCode]);
        var made = await ReadAsync(first);
        Assert.Equal((made, made with { Name = "Tuzatilgan" }), (await ReadAsync(again), await ReadAsync(corrected)));
        Assert.Equal([made with { Name = "Tuzatilgan" }], await api.GetAsync<List<Row>>(form.Path));
    }

    /// <summary>The second press met the first one while it was still being saved: its insert waits, then finds the row.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task SentAgain_WhileTheFirstIsBeingSaved_ChangesItToo(string kind)
    {
        using var api = await CookApi.CreateAsync(fixture);
        var form = await FormAsync(api, kind);
        var requestId = Guid.NewGuid();
        await using var first = await HeldTransaction.BeginAsync(fixture.Services, db =>
        {
            db.Add(form.Row(requestId));
            return Task.CompletedTask;
        });

        var second = SendAsync(api, form, "Tuzatilgan", requestId);
        await first.WaitUntilBlockingAsync(second);
        await first.CommitAsync();

        using var response = await second;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([(await ReadAsync(response)) with { Name = "Tuzatilgan" }], await api.GetAsync<List<Row>>(form.Path));
    }

    /// <summary>The first try was refused or its transaction failed: the same id is free, and the next try makes the row.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task SentAgain_AfterARefusal_MakesTheRow(string kind)
    {
        using var api = await CookApi.CreateAsync(fixture);
        var form = await FormAsync(api, kind);
        var requestId = Guid.NewGuid();

        using var refused = await SendAsync(api, form, " ", requestId);
        using var saved = await SendAsync(api, form, "Tuzatilgan", requestId);
        using var refusedAgain = await SendAsync(api, form, " ", requestId);

        Assert.Equal(
            [HttpStatusCode.BadRequest, HttpStatusCode.Created, HttpStatusCode.BadRequest],
            [refused.StatusCode, saved.StatusCode, refusedAgain.StatusCode]);
        var row = Assert.Single(await api.GetAsync<List<Row>>(form.Path));
        Assert.Equal((await ReadAsync(saved), "Tuzatilgan"), (row, row.Name));
    }

    /// <summary>A Mini App of the release before sends no id: each of its requests makes a row, as it did.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task WithoutAnId_EachRequestMakesARow(string kind)
    {
        using var api = await CookApi.CreateAsync(fixture);
        var form = await FormAsync(api, kind);

        using var first = await SendAsync(api, form, "Birinchi", null);
        using var second = await SendAsync(api, form, "Birinchi", null);

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Created], [first.StatusCode, second.StatusCode]);
        Assert.Equal(2, (await api.GetAsync<List<Row>>(form.Path)).Count);
    }

    /// <summary>An id that every form would share: their rows would all become one.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AnEmptyId_Is400(string kind)
    {
        using var api = await CookApi.CreateAsync(fixture);
        var form = await FormAsync(api, kind);

        using var response = await SendAsync(api, form, "Birinchi", Guid.Empty);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("clientRequestId", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Empty(await api.GetAsync<List<Row>>(form.Path));
    }

    /// <summary>The id says nothing about another cook's rows: it neither finds nor changes them.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task TheIdOfAnotherCooksRow_MakesARowOfTheirOwn(string kind)
    {
        using var api = await CookApi.CreateAsync(fixture);
        using var neighbour = await CookApi.CreateAsync(fixture);
        var form = await FormAsync(api, kind);
        var neighbours = await FormAsync(neighbour, kind);
        var requestId = Guid.NewGuid();

        using var first = await SendAsync(api, form, "Birinchi", requestId);
        using var other = await SendAsync(neighbour, neighbours, "Qo'shniniki", requestId);

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Created], [first.StatusCode, other.StatusCode]);
        Assert.Equal([await ReadAsync(first)], await api.GetAsync<List<Row>>(form.Path));
        Assert.Equal([await ReadAsync(other)], await neighbour.GetAsync<List<Row>>(neighbours.Path));
    }

    /// <summary>The set's dishes are the last try's too, saved as an edit saves them.</summary>
    [Fact]
    public async Task ASetSentAgain_HasTheDishesOfTheLastTry()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var palov = await SetEndpointsTests.DishAsync(api, "Palov", 35_000);
        var salad = await SetEndpointsTests.DishAsync(api, "Achichuk", 8_000, "salad");
        var bread = await SetEndpointsTests.DishAsync(api, "Non", 4_000, "other");
        var requestId = Guid.NewGuid();
        object Body(params (long DishId, int Qty)[] items) => new
        {
            name = "Tushlik", price = 40_000, items = items.Select(item => new { dishId = item.DishId, qty = item.Qty }).ToArray(), clientRequestId = requestId,
        };

        var made = await api.PostAsync<SetResponse>("/api/cook/sets", Body((palov.Id, 1), (salad.Id, 1)));
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{salad.Id}/archive", new { });
        var again = await api.PostAsync<SetResponse>("/api/cook/sets", Body((salad.Id, 1), (bread.Id, 3)));
        using var unknown = await api.Client.PostAsJsonAsync("/api/cook/sets", Body((palov.Id, 1), (long.MaxValue, 1)), CookApi.Json, Ct);

        Assert.Equal(made.Id, again.Id);
        Assert.Equal([(salad.Id, 1), (bread.Id, 3)], again.Items.Select(item => (item.DishId, item.Qty)));
        await CustomerApi.AssertProblemAsync(unknown, HttpStatusCode.BadRequest, "dish_not_found");
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        Assert.Equal(
            [(salad.Id, 1), (bread.Id, 3)],
            (await db.DishSetItems.IgnoreQueryFilters().Where(row => row.SetId == made.Id).OrderBy(row => row.Id).ToListAsync(Ct))
                .Select(row => (row.DishId, row.Qty)));
    }

    /// <summary>An address is never taken for another customer's or for the cook's own by an id both forms sent.</summary>
    [Fact]
    public async Task AnAddressIdOfAnotherPlace_Is409_AndChangesNothing()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (shared, first, second) = (await FormAsync(api, Shared), await FormAsync(api, Personal), await FormAsync(api, Personal));
        var (sharedId, personalId) = (Guid.NewGuid(), Guid.NewGuid());
        using var building = await SendAsync(api, shared, "IT Park", sharedId);
        using var home = await SendAsync(api, first, "Uy", personalId);

        using var otherCustomer = await SendAsync(api, second, "Boshqa", personalId);
        using var sharedForPersonal = await SendAsync(api, shared, "Boshqa", personalId);
        using var personalForShared = await SendAsync(api, first, "Boshqa", sharedId);

        foreach (var refused in new[] { otherCustomer, sharedForPersonal, personalForShared })
        {
            await CustomerApi.AssertProblemAsync(refused, HttpStatusCode.Conflict, "request_id_in_use");
        }

        Assert.Equal([await ReadAsync(building)], await api.GetAsync<List<Row>>(shared.Path));
        Assert.Equal([await ReadAsync(home)], await api.GetAsync<List<Row>>(first.Path));
        Assert.Empty(await api.GetAsync<List<Row>>(second.Path));
    }
}
