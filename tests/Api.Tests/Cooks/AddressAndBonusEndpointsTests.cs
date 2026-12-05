using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Cooks;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Cooks;

public sealed class AddressAndBonusEndpointsTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    private static object ItPark(long deliveryFee = 5_000, string? contactPhone = "90 123 45 67") => new
    {
        name = "IT Park",
        addressText = "Mirzo Ulug'bek tumani, IT Park",
        lat = 41.3409,
        lng = 69.3346,
        floorNote = "3-qavat, oshxona yonida",
        contactName = "Aziz",
        contactPhone,
        deliveryFee,
    };

    // ---- Addresses ----

    [Fact]
    public async Task Address_CreateListUpdateArchive()
    {
        using var api = await CookApi.CreateAsync(fixture);

        var created = await api.PostAsync<AddressResponse>("/api/cook/addresses", ItPark());

        Assert.Equal(("IT Park", 5_000L, "+998901234567", true), (created.Name, created.DeliveryFee, created.ContactPhone, created.Active));
        Assert.Equal((41.3409, 69.3346), (created.Lat, created.Lng));
        Assert.Equal([created.Id], (await api.GetAsync<List<AddressResponse>>("/api/cook/addresses")).Select(address => address.Id));

        var updated = await api.PutAsync<AddressResponse>($"/api/cook/addresses/{created.Id}", ItPark(deliveryFee: 0, contactPhone: null));
        Assert.Equal((0L, (string?)null), (updated.DeliveryFee, updated.ContactPhone));

        var archived = await api.PostAsync<AddressResponse>($"/api/cook/addresses/{created.Id}/archive", new { });
        Assert.False(archived.Active);
        Assert.Empty(await api.GetAsync<List<AddressResponse>>("/api/cook/addresses"));
        Assert.Single(await api.GetAsync<List<AddressResponse>>("/api/cook/addresses?active=false"));
        Assert.True((await api.PostAsync<AddressResponse>($"/api/cook/addresses/{created.Id}/restore", new { })).Active);
    }

    [Theory]
    [InlineData("", 5_000, 41.3, 69.3, null)]
    [InlineData("IT Park", -1, 41.3, 69.3, null)]
    [InlineData("IT Park", 5_000, 91.0, 69.3, null)]
    [InlineData("IT Park", 5_000, 41.3, null, null)]
    [InlineData("IT Park", 5_000, null, null, "12")]
    public async Task Address_InvalidFields_Return400(string name, long deliveryFee, double? lat, double? lng, string? contactPhone)
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var response = await api.Client.PostAsJsonAsync(
            "/api/cook/addresses", new { name, deliveryFee, lat, lng, contactPhone }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Bonus rules ----

    [Fact]
    public async Task BonusRules_EachTypeStoresItsValue()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var address = await api.PostAsync<AddressResponse>("/api/cook/addresses", ItPark());

        var free = await api.PostAsync<BonusRuleResponse>("/api/cook/bonus-rules", new { addressId = address.Id, type = "free_delivery", threshold = 10 });
        var gift = await api.PostAsync<BonusRuleResponse>("/api/cook/bonus-rules", new { type = "gift", threshold = 15, giftText = "Kompot" });
        var discount = await api.PostAsync<BonusRuleResponse>("/api/cook/bonus-rules", new { type = "discount", threshold = 20, discountPercent = 5 });

        Assert.Equal((address.Id, BonusType.FreeDelivery, 10, true), (free.AddressId, free.Type, free.Threshold, free.Active));
        Assert.Equal(((long?)null, "Kompot"), (gift.AddressId, gift.GiftText));
        Assert.Equal(5, discount.DiscountPercent);
        var rules = await api.GetAsync<List<BonusRuleResponse>>("/api/cook/bonus-rules");
        Assert.Equal(3, rules.Count);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var values = await db.BonusRules.IgnoreQueryFilters()
            .Where(rule => rule.CookId == api.Cook.CookId).OrderBy(rule => rule.Threshold)
            .Select(rule => rule.Value).ToListAsync(Ct);
        Assert.Null(values[0]);
        Assert.Contains("\"text\": \"Kompot\"", values[1]);
        Assert.Contains("\"percent\": 5", values[2]);
    }

    [Fact]
    public async Task BonusRule_UpdateAndDeactivate()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var rule = await api.PostAsync<BonusRuleResponse>("/api/cook/bonus-rules", new { type = "discount", threshold = 20, discountPercent = 5 });

        var updated = await api.PutAsync<BonusRuleResponse>(
            $"/api/cook/bonus-rules/{rule.Id}", new { type = "discount", threshold = 25, discountPercent = 10, active = false });

        Assert.Equal((25, 10, false), (updated.Threshold, updated.DiscountPercent, updated.Active));
    }

    [Theory]
    [InlineData("discount", 0, null, 5)]
    [InlineData("discount", 20, null, 0)]
    [InlineData("discount", 20, null, 101)]
    [InlineData("discount", 20, null, null)]
    [InlineData("gift", 15, "", null)]
    [InlineData("gift", 15, null, null)]
    public async Task BonusRule_InvalidValue_Returns400(string type, int threshold, string? giftText, int? discountPercent)
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var response = await api.Client.PostAsJsonAsync(
            "/api/cook/bonus-rules", new { type, threshold, giftText, discountPercent }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task BonusRule_OtherCooksAddress_Returns400()
    {
        using var a = await CookApi.CreateAsync(fixture);
        using var b = await CookApi.CreateAsync(fixture);
        var addressB = await b.PostAsync<AddressResponse>("/api/cook/addresses", ItPark());

        using var response = await a.Client.PostAsJsonAsync(
            "/api/cook/bonus-rules", new { addressId = addressB.Id, type = "free_delivery", threshold = 10 }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Isolation ----

    [Fact]
    public async Task OtherCooksAddressAndRule_Return404Everywhere()
    {
        using var a = await CookApi.CreateAsync(fixture);
        using var b = await CookApi.CreateAsync(fixture);
        var addressB = await b.PostAsync<AddressResponse>("/api/cook/addresses", ItPark());
        var ruleB = await b.PostAsync<BonusRuleResponse>("/api/cook/bonus-rules", new { type = "free_delivery", threshold = 10 });

        HttpResponseMessage[] responses =
        [
            await a.Client.GetAsync($"/api/cook/addresses/{addressB.Id}", Ct),
            await a.Client.PutAsJsonAsync($"/api/cook/addresses/{addressB.Id}", ItPark(deliveryFee: 1), CookApi.Json, Ct),
            await a.Client.PostAsJsonAsync($"/api/cook/addresses/{addressB.Id}/archive", new { }, Ct),
            await a.Client.PostAsJsonAsync($"/api/cook/addresses/{addressB.Id}/restore", new { }, Ct),
            await a.Client.GetAsync($"/api/cook/bonus-rules/{ruleB.Id}", Ct),
            await a.Client.PutAsJsonAsync($"/api/cook/bonus-rules/{ruleB.Id}", new { type = "free_delivery", threshold = 1 }, CookApi.Json, Ct),
        ];

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        Assert.Empty(await a.GetAsync<List<AddressResponse>>("/api/cook/addresses?active=false"));
        Assert.Empty(await a.GetAsync<List<BonusRuleResponse>>("/api/cook/bonus-rules"));
        Assert.Equal(5_000, (await b.GetAsync<AddressResponse>($"/api/cook/addresses/{addressB.Id}")).DeliveryFee);
        Assert.Equal(10, (await b.GetAsync<BonusRuleResponse>($"/api/cook/bonus-rules/{ruleB.Id}")).Threshold);
    }
}
