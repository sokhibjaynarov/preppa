using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Cooks;
using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Cooks;

/// <summary>Set catalog (step 17, SPEC "Setlar" → "Set katalogi"): /api/cook/sets.</summary>
public sealed class SetEndpointsTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    internal static async Task<DishResponse> DishAsync(CookApi api, string name, long price, string category = "second_course") =>
        await api.PostAsync<DishResponse>("/api/cook/dishes", new { name, category, price, defaultLimit = (int?)null });

    internal static object SetBody(string name, long price, params (long DishId, int Qty)[] items) => new
    {
        name,
        description = "Kunlik tushlik",
        price,
        defaultLimit = (int?)null,
        items = items.Select(item => new { dishId = item.DishId, qty = item.Qty }).ToArray(),
    };

    /// <summary>Palov 35 000, Achichuk 8 000, Non 4 000 ×2: separate sum 51 000.</summary>
    private static async Task<(DishResponse Palov, DishResponse Salad, DishResponse Bread)> LunchDishesAsync(CookApi api) =>
        (await DishAsync(api, "Palov", 35_000), await DishAsync(api, "Achichuk", 8_000, "salad"), await DishAsync(api, "Non", 4_000, "other"));

    [Fact]
    public async Task Create_ThenListAndGet_WithSumSavingAndComposition()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (palov, salad, bread) = await LunchDishesAsync(api);

        var created = await api.PostAsync<SetResponse>("/api/cook/sets", SetBody("Tushlik set", 45_000, (palov.Id, 1), (salad.Id, 1), (bread.Id, 2)));

        Assert.Equal(("Tushlik set", "Kunlik tushlik", 45_000L, false, false), (created.Name, created.Description, created.Price, created.Archived, created.HasArchivedDish));
        Assert.Equal(51_000, created.SeparateSum);
        Assert.Equal(6_000, created.Saving);
        Assert.Equal([("Palov", 1), ("Achichuk", 1), ("Non", 2)], created.Items.Select(item => (item.Name, item.Qty)));
        Assert.Equal([created.Id], (await api.GetAsync<List<SetResponse>>("/api/cook/sets")).Select(set => set.Id));
        Assert.Equal(created.Id, (await api.GetAsync<SetResponse>($"/api/cook/sets/{created.Id}")).Id);
    }

    [Fact]
    public async Task PriceAboveTheSum_IsSaved_WithNegativeSaving()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (palov, salad, _) = await LunchDishesAsync(api);

        var created = await api.PostAsync<SetResponse>("/api/cook/sets", SetBody("Qimmat", 50_000, (palov.Id, 1), (salad.Id, 1)));

        Assert.Equal(-7_000, created.Saving);
    }

    [Fact]
    public async Task Update_ReplacesTheWholeComposition()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (palov, salad, bread) = await LunchDishesAsync(api);
        var created = await api.PostAsync<SetResponse>("/api/cook/sets", SetBody("Tushlik set", 45_000, (palov.Id, 1), (salad.Id, 1)));

        var updated = await api.PutAsync<SetResponse>($"/api/cook/sets/{created.Id}", SetBody("Katta set", 40_000, (palov.Id, 1), (bread.Id, 3)));

        Assert.Equal(("Katta set", 40_000L), (updated.Name, updated.Price));
        Assert.Equal([(palov.Id, 1), (bread.Id, 3)], updated.Items.Select(item => (item.DishId, item.Qty)));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        Assert.Equal(2, await db.DishSetItems.IgnoreQueryFilters().CountAsync(row => row.SetId == created.Id, Ct));
    }

    public static TheoryData<string, long, int?, int[]> InvalidSets => new()
    {
        { "", 10_000, null, [1, 1] }, // name empty
        { new string('a', 81), 10_000, null, [1, 1] }, // name over 80
        { "Set", 0, null, [1, 1] }, // price below 1
        { "Set", 10_000, 0, [1, 1] }, // default limit 0
        { "Set", 10_000, null, [1] }, // one portion only
        { "Set", 10_000, null, [] }, // empty
        { "Set", 10_000, null, [0, 2] }, // qty 0
        { "Set", 10_000, null, [10, 1] }, // qty over 9
        { "Set", 10_000, null, [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1] }, // 11 kinds
    };

    [Theory]
    [MemberData(nameof(InvalidSets))]
    public async Task Create_InvalidFields_Return400(string name, long price, int? defaultLimit, int[] quantities)
    {
        using var api = await CookApi.CreateAsync(fixture);
        var dishes = new List<long>();
        for (var i = 0; i < quantities.Length; i++)
        {
            dishes.Add((await DishAsync(api, $"Taom {i}", 5_000)).Id);
        }

        using var response = await api.Client.PostAsJsonAsync("/api/cook/sets", new
        {
            name, price, defaultLimit, items = quantities.Select((qty, i) => new { dishId = dishes[i], qty }).ToArray(),
        }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SameDishTwice_Returns400()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (palov, _, _) = await LunchDishesAsync(api);

        using var response = await api.Client.PostAsJsonAsync("/api/cook/sets", SetBody("Set", 10_000, (palov.Id, 1), (palov.Id, 1)), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task OtherCooksDishInComposition_Returns400()
    {
        using var a = await CookApi.CreateAsync(fixture);
        using var b = await CookApi.CreateAsync(fixture);
        var own = await DishAsync(a, "Palov", 35_000);
        var foreign = await DishAsync(b, "Lag'mon", 30_000);

        using var response = await a.Client.PostAsJsonAsync("/api/cook/sets", SetBody("Set", 10_000, (own.Id, 1), (foreign.Id, 1)), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ArchivedDish_CannotBeAdded()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (palov, salad, _) = await LunchDishesAsync(api);
        await api.PostAsync<DishResponse>($"/api/cook/dishes/{salad.Id}/archive", new { });

        using var response = await api.Client.PostAsJsonAsync("/api/cook/sets", SetBody("Set", 10_000, (palov.Id, 1), (salad.Id, 1)), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("dish_archived", await DishEndpointsTests.CodeAsync(response));
    }

    [Fact]
    public async Task DishArchivedLater_SetStays_WithTheMark_AndCanStillBeRenamed()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (palov, salad, _) = await LunchDishesAsync(api);
        var set = await api.PostAsync<SetResponse>("/api/cook/sets", SetBody("Set", 40_000, (palov.Id, 1), (salad.Id, 1)));

        await api.PostAsync<DishResponse>($"/api/cook/dishes/{salad.Id}/archive", new { });

        var listed = Assert.Single(await api.GetAsync<List<SetResponse>>("/api/cook/sets"));
        Assert.True(listed.HasArchivedDish);
        Assert.True(listed.Items.Single(item => item.DishId == salad.Id).Archived);
        var renamed = await api.PutAsync<SetResponse>($"/api/cook/sets/{set.Id}", SetBody("Yangi nom", 40_000, (palov.Id, 1), (salad.Id, 1)));
        Assert.Equal("Yangi nom", renamed.Name);
    }

    [Fact]
    public async Task Archive_HidesFromActiveList_RestoreBringsBack()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (palov, salad, _) = await LunchDishesAsync(api);
        var set = await api.PostAsync<SetResponse>("/api/cook/sets", SetBody("Set", 40_000, (palov.Id, 1), (salad.Id, 1)));

        Assert.True((await api.PostAsync<SetResponse>($"/api/cook/sets/{set.Id}/archive", new { })).Archived);
        Assert.Empty(await api.GetAsync<List<SetResponse>>("/api/cook/sets"));
        Assert.Single(await api.GetAsync<List<SetResponse>>("/api/cook/sets?archived=true"));
        Assert.False((await api.PostAsync<SetResponse>($"/api/cook/sets/{set.Id}/restore", new { })).Archived);
    }

    [Fact]
    public async Task Photo_UploadAndDelete()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (palov, salad, _) = await LunchDishesAsync(api);
        var set = await api.PostAsync<SetResponse>("/api/cook/sets", SetBody("Set", 40_000, (palov.Id, 1), (salad.Id, 1)));

        using var upload = await api.UploadAsync($"/api/cook/sets/{set.Id}/photo", CookApi.Jpeg(400, 300));
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        var withPhoto = (await upload.Content.ReadFromJsonAsync<SetResponse>(CookApi.Json, Ct))!;
        Assert.StartsWith($"{ApiFactory.ImageBaseUrl}/cooks/{api.Cook.CookId}/sets/", withPhoto.PhotoUrl);
        var key = DishEndpointsTests.KeyOf(withPhoto.PhotoUrl);

        using var delete = await api.Client.DeleteAsync($"/api/cook/sets/{set.Id}/photo", Ct);
        Assert.Equal(HttpStatusCode.OK, delete.StatusCode);
        Assert.Null((await delete.Content.ReadFromJsonAsync<SetResponse>(CookApi.Json, Ct))!.PhotoUrl);
        Assert.False(fixture.Factory.Images.Objects.ContainsKey(key));
    }

    [Fact]
    public async Task Photo_StorageFails_Returns503()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (palov, salad, _) = await LunchDishesAsync(api);
        var set = await api.PostAsync<SetResponse>("/api/cook/sets", SetBody("Set", 40_000, (palov.Id, 1), (salad.Id, 1)));
        var prefix = $"cooks/{api.Cook.CookId}/sets/";
        fixture.Factory.Images.FailWritesUnder(prefix, new ImageStoreUnavailableException(new HttpRequestException()));
        try
        {
            using var response = await api.UploadAsync($"/api/cook/sets/{set.Id}/photo", CookApi.Jpeg(100, 100));

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("images_unavailable", await DishEndpointsTests.CodeAsync(response));
        }
        finally
        {
            fixture.Factory.Images.ClearWriteFaults(prefix);
        }
    }

    [Fact]
    public async Task OtherCooksSet_Returns404Everywhere()
    {
        using var a = await CookApi.CreateAsync(fixture);
        using var b = await CookApi.CreateAsync(fixture);
        var (palov, salad, _) = await LunchDishesAsync(b);
        var setB = await b.PostAsync<SetResponse>("/api/cook/sets", SetBody("Set", 40_000, (palov.Id, 1), (salad.Id, 1)));
        var ownDish = await DishAsync(a, "Palov", 1_000);
        var ownDish2 = await DishAsync(a, "Non", 1_000);

        HttpResponseMessage[] responses =
        [
            await a.Client.GetAsync($"/api/cook/sets/{setB.Id}", Ct),
            await a.Client.PutAsJsonAsync($"/api/cook/sets/{setB.Id}", SetBody("X", 1, (ownDish.Id, 1), (ownDish2.Id, 1)), Ct),
            await a.Client.PostAsJsonAsync($"/api/cook/sets/{setB.Id}/archive", new { }, Ct),
            await a.Client.PostAsJsonAsync($"/api/cook/sets/{setB.Id}/restore", new { }, Ct),
            await a.UploadAsync($"/api/cook/sets/{setB.Id}/photo", CookApi.Jpeg(100, 100)),
            await a.Client.DeleteAsync($"/api/cook/sets/{setB.Id}/photo", Ct),
        ];

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        Assert.Empty(await a.GetAsync<List<SetResponse>>("/api/cook/sets?archived=true"));
        Assert.Equal(("Set", 40_000L), ((await b.GetAsync<SetResponse>($"/api/cook/sets/{setB.Id}")).Name, (await b.GetAsync<SetResponse>($"/api/cook/sets/{setB.Id}")).Price));
    }
}
