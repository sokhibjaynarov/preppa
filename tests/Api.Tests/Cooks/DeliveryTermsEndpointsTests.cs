using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Preppa.Api.Cooks;
using Preppa.Domain.Delivery;

namespace Preppa.Api.Tests.Cooks;

/// <summary>
/// 19-qadam "Yetkazish" screen: <c>GET/PUT /api/cook/delivery</c>. One set of terms per cook for every address; the
/// start checklist's delivery step is done once the cook saved them on purpose. Bonus rules are gone.
/// </summary>
public sealed class DeliveryTermsEndpointsTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NewCook_FixedZero_NotConfigured()
    {
        using var api = await CookApi.CreateAsync(fixture);

        var terms = await api.GetAsync<DeliveryTermsResponse>("/api/cook/delivery");

        Assert.Equal((DeliveryMode.Fixed, 0L, false, false), (terms.Mode, terms.FixedFee, terms.Configured, terms.Pickup.Enabled));
        Assert.False((await api.GetAsync<JsonObject>("/api/cook/start"))["deliveryConfigured"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Put_Distance_RoundTrips_AndTheStartStepIsDone()
    {
        using var api = await CookApi.CreateAsync(fixture);

        var saved = await api.PutAsync<DeliveryTermsResponse>("/api/cook/delivery", Distance());

        Assert.Equal(
            (DeliveryMode.Distance, 10_000L, 2_000L, (decimal?)7m, (long?)null, (int?)5, (decimal?)1.5m, true),
            (saved.Mode, saved.BaseFee, saved.PerKmFee, saved.MaxRadiusKm, saved.FreeFromSubtotal, saved.FreeFromPortions, saved.FreeWithinKm, saved.Configured));
        Assert.Equal((41.2777, 69.1777), (saved.Kitchen!.Lat, saved.Kitchen.Lng));
        Assert.Equal(("Amir Temur 12", "Yashil darvoza", "Tayyor bo'lganda bot yozadi"), (saved.Pickup.Text, saved.Pickup.Landmark, saved.Pickup.Note));
        Assert.Equal(saved, await api.GetAsync<DeliveryTermsResponse>("/api/cook/delivery"));
        Assert.True((await api.GetAsync<JsonObject>("/api/cook/start"))["deliveryConfigured"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("free", DeliveryMode.Free, 0)]
    [InlineData("fixed", DeliveryMode.Fixed, 12_000)]
    [InlineData("taxi", DeliveryMode.Taxi, 0)]
    public async Task Put_EachWayWithoutAPoint_RoundTrips_AndTheStartStepIsDone(string mode, DeliveryMode expected, long fixedFee)
    {
        using var api = await CookApi.CreateAsync(fixture);

        var saved = await api.PutAsync<DeliveryTermsResponse>("/api/cook/delivery", new
        {
            mode, fixedFee, baseFee = 0, perKmFee = 0, maxRadiusKm = (decimal?)null, kitchen = (object?)null,
            freeFromSubtotal = (long?)null, freeFromPortions = (int?)null, freeWithinKm = (decimal?)null,
            pickup = new { enabled = false, text = (string?)null, landmark = (string?)null, note = (string?)null, point = (object?)null },
        });

        Assert.Equal((expected, fixedFee, true), (saved.Mode, saved.FixedFee, saved.Configured));
        Assert.Equal(saved, await api.GetAsync<DeliveryTermsResponse>("/api/cook/delivery"));
        Assert.True((await api.GetAsync<JsonObject>("/api/cook/start"))["deliveryConfigured"]!.GetValue<bool>());
    }


    [Fact]
    public async Task Put_Invalid_IsAValidationProblem_NamingTheFields()
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var response = await api.Client.PutAsJsonAsync("/api/cook/delivery", new
        {
            mode = "distance", fixedFee = 0, baseFee = -1, perKmFee = 2000, maxRadiusKm = 0.2, kitchen = (object?)null,
            freeFromSubtotal = (long?)null, freeFromPortions = 0, freeWithinKm = (decimal?)null,
            pickup = new { enabled = true, text = " ", landmark = (string?)null, note = (string?)null, point = (object?)null },
        }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["errors"]!.AsObject();
        foreach (var field in new[] { "baseFee", "maxRadiusKm", "kitchen", "freeFromPortions", "pickupText" })
        {
            Assert.True(errors.ContainsKey(field), field);
        }
    }

    /// <summary>The first save sent twice at once (a double tap): one row per cook, and the later save's values stay in it.</summary>
    [Fact]
    public async Task FirstSave_TwiceAtOnce_BothSucceed()
    {
        using var api = await CookApi.CreateAsync(fixture);
        await using var other = await HeldTransaction.BeginAsync(fixture.Services, db =>
        {
            var terms = DeliveryTerms.Default(api.Cook.CookId);
            terms.FixedFee = 7_000;
            db.DeliveryTerms.Add(terms);
            return Task.CompletedTask;
        });

        var save = api.Client.PutAsJsonAsync("/api/cook/delivery", Distance(), CookApi.Json, Ct);
        await other.WaitUntilBlockingAsync(save);
        await other.CommitAsync();
        using var response = await save;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = await response.Content.ReadFromJsonAsync<DeliveryTermsResponse>(CookApi.Json, Ct);
        Assert.Equal((DeliveryMode.Distance, 0L, 10_000L, true), (saved!.Mode, saved.FixedFee, saved.BaseFee, saved.Configured));
        Assert.Equal(saved, await api.GetAsync<DeliveryTermsResponse>("/api/cook/delivery"));
    }

    [Fact]
    public async Task EachCookSeesOnlyTheirOwnTerms()
    {
        using var first = await CookApi.CreateAsync(fixture);
        using var second = await CookApi.CreateAsync(fixture);
        await first.PutAsync<DeliveryTermsResponse>("/api/cook/delivery", Distance());

        var other = await second.GetAsync<DeliveryTermsResponse>("/api/cook/delivery");

        Assert.Equal((DeliveryMode.Fixed, false, (DeliveryPoint?)null), (other.Mode, other.Configured, other.Kitchen));
    }

    [Fact]
    public async Task BonusRules_AreGone()
    {
        using var api = await CookApi.CreateAsync(fixture);
        using var response = await api.Client.GetAsync("/api/cook/bonus-rules", Ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    internal static object Distance() => new
    {
        mode = "distance",
        fixedFee = 0,
        baseFee = 10_000,
        perKmFee = 2_000,
        maxRadiusKm = 7m,
        kitchen = new { lat = 41.2777, lng = 69.1777 },
        freeFromSubtotal = (long?)null,
        freeFromPortions = 5,
        freeWithinKm = 1.5m,
        pickup = new { enabled = true, text = "Amir Temur 12", landmark = "Yashil darvoza", note = "Tayyor bo'lganda bot yozadi", point = new { lat = 41.2777, lng = 69.1777 } },
    };
}
