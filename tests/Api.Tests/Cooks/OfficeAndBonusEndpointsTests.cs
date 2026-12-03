using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Cooks;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Cooks;

public sealed class OfficeAndBonusEndpointsTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    private static object ItPark(long deliveryFee = 5_000, string? contactPhone = "90 123 45 67") => new
    {
        name = "IT Park",
        address = "Mirzo Ulug'bek tumani, IT Park",
        lat = 41.3409,
        lng = 69.3346,
        floorNote = "3-qavat, oshxona yonida",
        contactName = "Aziz",
        contactPhone,
        deliveryFee,
    };

    // ---- Offices ----

    [Fact]
    public async Task Office_CreateListUpdateArchive()
    {
        using var api = await CookApi.CreateAsync(fixture);

        var created = await api.PostAsync<OfficeResponse>("/api/cook/offices", ItPark());

        Assert.Equal(("IT Park", 5_000L, "+998901234567", true), (created.Name, created.DeliveryFee, created.ContactPhone, created.Active));
        Assert.Equal((41.3409, 69.3346), (created.Lat, created.Lng));
        Assert.Equal([created.Id], (await api.GetAsync<List<OfficeResponse>>("/api/cook/offices")).Select(office => office.Id));

        var updated = await api.PutAsync<OfficeResponse>($"/api/cook/offices/{created.Id}", ItPark(deliveryFee: 0, contactPhone: null));
        Assert.Equal((0L, (string?)null), (updated.DeliveryFee, updated.ContactPhone));

        var archived = await api.PostAsync<OfficeResponse>($"/api/cook/offices/{created.Id}/archive", new { });
        Assert.False(archived.Active);
        Assert.Empty(await api.GetAsync<List<OfficeResponse>>("/api/cook/offices"));
        Assert.Single(await api.GetAsync<List<OfficeResponse>>("/api/cook/offices?active=false"));
        Assert.True((await api.PostAsync<OfficeResponse>($"/api/cook/offices/{created.Id}/restore", new { })).Active);
    }

    [Theory]
    [InlineData("", 5_000, 41.3, 69.3, null)]
    [InlineData("IT Park", -1, 41.3, 69.3, null)]
    [InlineData("IT Park", 5_000, 91.0, 69.3, null)]
    [InlineData("IT Park", 5_000, 41.3, null, null)]
    [InlineData("IT Park", 5_000, null, null, "12")]
    public async Task Office_InvalidFields_Return400(string name, long deliveryFee, double? lat, double? lng, string? contactPhone)
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var response = await api.Client.PostAsJsonAsync(
            "/api/cook/offices", new { name, deliveryFee, lat, lng, contactPhone }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Bonus rules ----

    [Fact]
    public async Task BonusRules_EachTypeStoresItsValue()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var office = await api.PostAsync<OfficeResponse>("/api/cook/offices", ItPark());

        var free = await api.PostAsync<BonusRuleResponse>("/api/cook/bonus-rules", new { officeId = office.Id, type = "free_delivery", threshold = 10 });
        var gift = await api.PostAsync<BonusRuleResponse>("/api/cook/bonus-rules", new { type = "gift", threshold = 15, giftText = "Kompot" });
        var discount = await api.PostAsync<BonusRuleResponse>("/api/cook/bonus-rules", new { type = "discount", threshold = 20, discountPercent = 5 });

        Assert.Equal((office.Id, BonusType.FreeDelivery, 10, true), (free.OfficeId, free.Type, free.Threshold, free.Active));
        Assert.Equal(((long?)null, "Kompot"), (gift.OfficeId, gift.GiftText));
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
    public async Task BonusRule_OtherCooksOffice_Returns400()
    {
        using var a = await CookApi.CreateAsync(fixture);
        using var b = await CookApi.CreateAsync(fixture);
        var officeB = await b.PostAsync<OfficeResponse>("/api/cook/offices", ItPark());

        using var response = await a.Client.PostAsJsonAsync(
            "/api/cook/bonus-rules", new { officeId = officeB.Id, type = "free_delivery", threshold = 10 }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Isolation ----

    [Fact]
    public async Task OtherCooksOfficeAndRule_Return404Everywhere()
    {
        using var a = await CookApi.CreateAsync(fixture);
        using var b = await CookApi.CreateAsync(fixture);
        var officeB = await b.PostAsync<OfficeResponse>("/api/cook/offices", ItPark());
        var ruleB = await b.PostAsync<BonusRuleResponse>("/api/cook/bonus-rules", new { type = "free_delivery", threshold = 10 });

        HttpResponseMessage[] responses =
        [
            await a.Client.GetAsync($"/api/cook/offices/{officeB.Id}", Ct),
            await a.Client.PutAsJsonAsync($"/api/cook/offices/{officeB.Id}", ItPark(deliveryFee: 1), CookApi.Json, Ct),
            await a.Client.PostAsJsonAsync($"/api/cook/offices/{officeB.Id}/archive", new { }, Ct),
            await a.Client.PostAsJsonAsync($"/api/cook/offices/{officeB.Id}/restore", new { }, Ct),
            await a.Client.GetAsync($"/api/cook/bonus-rules/{ruleB.Id}", Ct),
            await a.Client.PutAsJsonAsync($"/api/cook/bonus-rules/{ruleB.Id}", new { type = "free_delivery", threshold = 1 }, CookApi.Json, Ct),
        ];

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        Assert.Empty(await a.GetAsync<List<OfficeResponse>>("/api/cook/offices?active=false"));
        Assert.Empty(await a.GetAsync<List<BonusRuleResponse>>("/api/cook/bonus-rules"));
        Assert.Equal(5_000, (await b.GetAsync<OfficeResponse>($"/api/cook/offices/{officeB.Id}")).DeliveryFee);
        Assert.Equal(10, (await b.GetAsync<BonusRuleResponse>($"/api/cook/bonus-rules/{ruleB.Id}")).Threshold);
    }
}
