using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Addresses;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Tests.Cooks;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Deadlines;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Tests.Isolation;

/// <summary>
/// SPEC acceptance: a cook's token asking for another cook's menu, order or customer gets 404. Plan decision 12 (step 9):
/// every <c>/api/cook</c> endpoint the API maps is listed with a probe from cook A at cook B's rows.
/// </summary>
public sealed class CookIsolationTests(ApiPostgresFixture fixture)
{
    public enum Resource
    {
        Menu,
        Order,
        Customer,
    }

    private static string Path(Resource resource, SeededCookData data) => resource switch
    {
        Resource.Menu => $"/api/cook/menus/{data.MenuId}",
        Resource.Order => $"/api/cook/orders/{data.OrderId}",
        Resource.Customer => $"/api/cook/customers/{data.CookCustomerId}",
        _ => throw new ArgumentOutOfRangeException(nameof(resource)),
    };

    private const string Sentinel = "sentinel-cook-b";

    internal enum Expect
    {
        /// <summary>Cook B's resource id: 404, and nothing of B changes.</summary>
        NotFound,

        /// <summary>No B resource id in the route: any answer below 500, none of B's data in it.</summary>
        NoVictimData,
    }

    /// <summary>Cook B's rows the probes aim at.</summary>
    internal sealed record Victim(
        CustomerWorld World, long OrderId, long CustomerId, long PhoneCustomerId, long PersonalAddressId, long CourierLinkId, long CourierPaymentId,
        long ReceiptId, long BonusId);

    internal sealed record Probe(Expect Expect, Func<HttpClient, Victim, Task<HttpResponseMessage>> Send);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonContent Body(object value) => JsonContent.Create(value, options: CookApi.Json);

    private static object Shared(string name) => new { name, lat = 41.3, lng = 69.2, addressText = "x" };

    private static object Order(Victim v) => new
    {
        clientRequestId = Guid.NewGuid(), cookCustomerId = v.CustomerId, addressId = v.World.AddressId,
        items = new[] { new { menuItemId = v.World.PlovItemId, qty = 1 } }, paymentMethod = "cash",
    };

    /// <summary>
    /// Plan decision 12: every <c>/api/cook</c> endpoint, as "METHOD route template", with a probe from cook A at cook B.
    /// A new endpoint without a probe fails <see cref="EveryCookEndpoint_HasAnIsolationProbe"/>.
    /// </summary>
    internal static readonly Dictionary<string, Probe> Probes = new()
    {
        // Addresses (shared) and the delivery terms (step 19).
        ["GET /api/cook/addresses/"] = new(Expect.NoVictimData, (c, _) => c.GetAsync("/api/cook/addresses?active=false", Ct)),
        ["GET /api/cook/addresses/{id:long}"] = new(Expect.NotFound, (c, v) => c.GetAsync($"/api/cook/addresses/{v.World.AddressId}", Ct)),
        ["POST /api/cook/addresses/"] = new(Expect.NoVictimData, (c, _) => c.PostAsync("/api/cook/addresses", Body(Shared("A manzil")), Ct)),
        ["PUT /api/cook/addresses/{id:long}"] = new(Expect.NotFound, (c, v) => c.PutAsync($"/api/cook/addresses/{v.World.AddressId}", Body(Shared("Hijacked")), Ct)),
        ["POST /api/cook/addresses/{id:long}/archive"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/addresses/{v.World.AddressId}/archive", Body(new { }), Ct)),
        ["POST /api/cook/addresses/{id:long}/restore"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/addresses/{v.World.InactiveAddressId}/restore", Body(new { }), Ct)),
        ["GET /api/cook/delivery"] = new(Expect.NoVictimData, (c, _) => c.GetAsync("/api/cook/delivery", Ct)),
        ["PUT /api/cook/delivery"] = new(Expect.NoVictimData, (c, _) => c.PutAsync(
            "/api/cook/delivery", Body(new { mode = "fixed", fixedFee = 1_000, pickup = new { enabled = true, text = "A oshxona" } }), Ct)),

        // Customers and their personal addresses.
        ["GET /api/cook/customers/"] = new(Expect.NoVictimData, (c, _) => c.GetAsync($"/api/cook/customers?query={Sentinel}", Ct)),
        ["GET /api/cook/customers/{id:long}"] = new(Expect.NotFound, (c, v) => c.GetAsync($"/api/cook/customers/{v.CustomerId}", Ct)),
        ["POST /api/cook/customers/"] = new(Expect.NoVictimData, (c, v) => c.PostAsync(
            "/api/cook/customers", Body(new { name = "A mijoz", phone = "90 111 22 33", addressId = v.World.AddressId }), Ct)),
        // Step 10: the customer card and payments.
        ["GET /api/cook/customers/{id:long}/debt"] = new(Expect.NotFound, (c, v) => c.GetAsync($"/api/cook/customers/{v.CustomerId}/debt", Ct)),
        ["POST /api/cook/customers/{id:long}/payments"] = new(Expect.NotFound, (c, v) => c.PostAsync(
            $"/api/cook/customers/{v.CustomerId}/payments", Body(new { clientRequestId = Guid.NewGuid(), amount = 1_000, method = "cash" }), Ct)),
        ["GET /api/cook/customers/{id:long}/addresses"] = new(Expect.NotFound, (c, v) => c.GetAsync($"/api/cook/customers/{v.PhoneCustomerId}/addresses", Ct)),
        ["POST /api/cook/customers/{id:long}/addresses"] = new(Expect.NotFound, (c, v) => c.PostAsync(
            $"/api/cook/customers/{v.PhoneCustomerId}/addresses", Body(new { name = "Uy", addressText = "Hijacked" }), Ct)),
        ["PUT /api/cook/customers/{id:long}/addresses/{addressId:long}"] = new(Expect.NotFound, (c, v) => c.PutAsync(
            $"/api/cook/customers/{v.PhoneCustomerId}/addresses/{v.PersonalAddressId}", Body(new { name = "Uy", addressText = "Hijacked" }), Ct)),
        ["POST /api/cook/customers/{id:long}/addresses/{addressId:long}/deactivate"] = new(Expect.NotFound, (c, v) => c.PostAsync(
            $"/api/cook/customers/{v.PhoneCustomerId}/addresses/{v.PersonalAddressId}/deactivate", Body(new { }), Ct)),
        ["POST /api/cook/customers/{id:long}/forget"] = new(Expect.NotFound, (c, v) => c.PostAsync(
            $"/api/cook/customers/{v.PhoneCustomerId}/forget", Body(new { }), Ct)),

        // Dishes.
        ["GET /api/cook/dishes/"] = new(Expect.NoVictimData, (c, _) => c.GetAsync("/api/cook/dishes?archived=true", Ct)),
        ["GET /api/cook/dishes/{id:long}"] = new(Expect.NotFound, (c, v) => c.GetAsync($"/api/cook/dishes/{v.World.PlovDishId}", Ct)),
        ["POST /api/cook/dishes/"] = new(Expect.NoVictimData, (c, _) => c.PostAsync(
            "/api/cook/dishes", Body(new { name = "A taom", category = "second_course", price = 1_000 }), Ct)),
        ["PUT /api/cook/dishes/{id:long}"] = new(Expect.NotFound, (c, v) => c.PutAsync(
            $"/api/cook/dishes/{v.World.PlovDishId}", Body(new { name = "Hijacked", category = "second_course", price = 1_000 }), Ct)),
        ["POST /api/cook/dishes/{id:long}/archive"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/dishes/{v.World.PlovDishId}/archive", Body(new { }), Ct)),
        ["POST /api/cook/dishes/{id:long}/restore"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/dishes/{v.World.PlovDishId}/restore", Body(new { }), Ct)),
        ["PUT /api/cook/dishes/{id:long}/photo"] = new(Expect.NotFound, (c, v) => c.PutAsync($"/api/cook/dishes/{v.World.PlovDishId}/photo", Photo(), Ct)),
        ["DELETE /api/cook/dishes/{id:long}/photo"] = new(Expect.NotFound, (c, v) => c.DeleteAsync($"/api/cook/dishes/{v.World.PlovDishId}/photo", Ct)),
        // Cook bonuses (2026-12-16).
        ["GET /api/cook/bonuses/"] = new(Expect.NoVictimData, (c, _) => c.GetAsync("/api/cook/bonuses?archived=true", Ct)),
        ["GET /api/cook/bonuses/{id:long}"] = new(Expect.NotFound, (c, v) => c.GetAsync($"/api/cook/bonuses/{v.BonusId}", Ct)),
        ["POST /api/cook/bonuses/"] = new(Expect.NoVictimData, (c, _) => c.PostAsync("/api/cook/bonuses", Body(new { name = "A bonus" }), Ct)),
        ["PUT /api/cook/bonuses/{id:long}"] = new(Expect.NotFound, (c, v) => c.PutAsync($"/api/cook/bonuses/{v.BonusId}", Body(new { name = "Hijacked" }), Ct)),
        ["POST /api/cook/bonuses/{id:long}/archive"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/bonuses/{v.BonusId}/archive", Body(new { }), Ct)),
        ["POST /api/cook/bonuses/{id:long}/restore"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/bonuses/{v.BonusId}/restore", Body(new { }), Ct)),
        ["PUT /api/cook/bonuses/{id:long}/photo"] = new(Expect.NotFound, (c, v) => c.PutAsync($"/api/cook/bonuses/{v.BonusId}/photo", Photo(), Ct)),
        ["DELETE /api/cook/bonuses/{id:long}/photo"] = new(Expect.NotFound, (c, v) => c.DeleteAsync($"/api/cook/bonuses/{v.BonusId}/photo", Ct)),
        ["GET /api/cook/bonus-defaults/"] = new(Expect.NoVictimData, (c, _) => c.GetAsync("/api/cook/bonus-defaults?date=2099-01-01", Ct)),

        // Step 17: the set catalog.
        ["GET /api/cook/sets/"] = new(Expect.NoVictimData, (c, _) => c.GetAsync("/api/cook/sets?archived=false", Ct)),
        ["GET /api/cook/sets/{id:long}"] = new(Expect.NotFound, (c, v) => c.GetAsync($"/api/cook/sets/{v.World.SetId}", Ct)),
        ["POST /api/cook/sets/"] = new(Expect.NoVictimData, (c, v) => c.PostAsync(
            "/api/cook/sets", Body(new { name = "A set", price = 1_000, items = new[] { new { dishId = v.World.PlovDishId, qty = 2 } } }), Ct)),
        ["PUT /api/cook/sets/{id:long}"] = new(Expect.NotFound, (c, v) => c.PutAsync(
            $"/api/cook/sets/{v.World.SetId}", Body(new { name = "Hijacked", price = 1_000, items = new[] { new { dishId = v.World.PlovDishId, qty = 2 } } }), Ct)),
        ["POST /api/cook/sets/{id:long}/archive"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/sets/{v.World.SetId}/archive", Body(new { }), Ct)),
        ["POST /api/cook/sets/{id:long}/restore"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/sets/{v.World.SetId}/restore", Body(new { }), Ct)),
        ["PUT /api/cook/sets/{id:long}/photo"] = new(Expect.NotFound, (c, v) => c.PutAsync($"/api/cook/sets/{v.World.SetId}/photo", Photo(), Ct)),
        ["DELETE /api/cook/sets/{id:long}/photo"] = new(Expect.NotFound, (c, v) => c.DeleteAsync($"/api/cook/sets/{v.World.SetId}/photo", Ct)),

        // Groups, group link, bot profile, settings, photo, home, location fallback.
        ["GET /api/cook/groups/"] = new(Expect.NoVictimData, (c, _) => c.GetAsync("/api/cook/groups", Ct)),
        ["PUT /api/cook/groups/{id:long}"] = new(Expect.NotFound, (c, v) => c.PutAsync(
            $"/api/cook/groups/{v.World.GroupId}", Body(new { language = "ru", addressIds = Array.Empty<long>() }), Ct)),
        ["GET /api/cook/group-link/"] = new(Expect.NoVictimData, (c, _) => c.GetAsync("/api/cook/group-link", Ct)),
        ["POST /api/cook/group-link/rotate"] = new(Expect.NoVictimData, (c, _) => c.PostAsync("/api/cook/group-link/rotate", Body(new { }), Ct)),
        ["PATCH /api/cook/bot-profile"] = new(Expect.NoVictimData, (c, _) => c.PatchAsync("/api/cook/bot-profile", Body(new { name = "A oshxona" }), Ct)),
        ["GET /api/cook/settings"] = new(Expect.NoVictimData, (c, _) => c.GetAsync("/api/cook/settings", Ct)),
        ["PUT /api/cook/settings"] = new(Expect.NoVictimData, (c, _) => c.PutAsync("/api/cook/settings", Body(new { workDays = new[] { 1 }, language = "uz" }), Ct)),
        // 21-qadam: the cook's public site. Whose a taken name is, the answer does not say.
        ["GET /api/cook/site/"] = new(Expect.NoVictimData, (c, _) => c.GetAsync("/api/cook/site", Ct)),
        ["PUT /api/cook/site/"] = new(Expect.NoVictimData, (c, v) => c.PutAsync("/api/cook/site", Body(new { slug = $"b-{v.World.Cook.CookId}", accent = "blue" }), Ct)),
        ["GET /api/cook/site/slug"] = new(Expect.NoVictimData, (c, v) => c.GetAsync($"/api/cook/site/slug?value=b-{v.World.Cook.CookId}", Ct)),
        ["PUT /api/cook/photo"] = new(Expect.NoVictimData, (c, _) => c.PutAsync("/api/cook/photo", Photo(), Ct)),
        ["GET /api/cook/start"] = new(Expect.NoVictimData, (c, _) => c.GetAsync("/api/cook/start", Ct)),
        ["GET /api/cook/today"] = new(Expect.NoVictimData, (c, _) => c.GetAsync("/api/cook/today", Ct)),
        // Step 12: B's orders are today; their dish and address names carry the sentinel.
        ["GET /api/cook/reports"] = new(Expect.NoVictimData, (c, _) => c.GetAsync("/api/cook/reports?granularity=week", Ct)),
        ["POST /api/cook/location-request"] = new(Expect.NoVictimData, (c, _) => c.PostAsync("/api/cook/location-request", Body(new { }), Ct)),
        ["GET /api/cook/location-request"] = new(Expect.NoVictimData, (c, _) => c.GetAsync("/api/cook/location-request", Ct)),

        // Menus.
        ["GET /api/cook/menus/"] = new(Expect.NoVictimData, (c, _) => c.GetAsync("/api/cook/menus", Ct)),
        ["GET /api/cook/menus/{id:long}"] = new(Expect.NotFound, (c, v) => c.GetAsync($"/api/cook/menus/{v.World.MenuId}", Ct)),
        ["POST /api/cook/menus/"] = new(Expect.NoVictimData, (c, v) => c.PostAsync("/api/cook/menus", Body(new
        {
            date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)), deadline = "10:00",
            items = new[] { new { dishId = v.World.PlovDishId, price = 1_000 } },
        }), Ct)),
        ["PUT /api/cook/menus/{id:long}"] = new(Expect.NotFound, (c, v) => c.PutAsync($"/api/cook/menus/{v.World.MenuId}", Body(new
        {
            date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(31)), deadline = "10:00", items = Array.Empty<object>(),
        }), Ct)),
        ["POST /api/cook/menus/copy-last"] = new(Expect.NoVictimData, (c, _) => c.PostAsync(
            "/api/cook/menus/copy-last", Body(new { date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(32)) }), Ct)),
        ["POST /api/cook/menus/{id:long}/publish"] = new(Expect.NotFound, (c, v) => c.PostAsync(
            $"/api/cook/menus/{v.World.MenuId}/publish", Body(new { groupIds = Array.Empty<long>() }), Ct)),
        ["POST /api/cook/menus/{id:long}/groups"] = new(Expect.NotFound, (c, v) => c.PostAsync(
            $"/api/cook/menus/{v.World.MenuId}/groups", Body(new { groupIds = new[] { v.World.GroupId } }), Ct)),
        ["POST /api/cook/menus/{id:long}/items"] = new(Expect.NotFound, (c, v) => c.PostAsync(
            $"/api/cook/menus/{v.World.MenuId}/items", Body(new { dishId = v.World.PlovDishId, price = 1_000 }), Ct)),
        ["PATCH /api/cook/menus/{id:long}/items/{itemId:long}"] = new(Expect.NotFound, (c, v) => c.PatchAsync(
            $"/api/cook/menus/{v.World.MenuId}/items/{v.World.PlovItemId}", Body(new { soldOut = true }), Ct)),
        ["DELETE /api/cook/menus/{id:long}/items/{itemId:long}"] = new(Expect.NotFound, (c, v) => c.DeleteAsync(
            $"/api/cook/menus/{v.World.MenuId}/items/{v.World.SaladItemId}", Ct)),
        ["POST /api/cook/menus/{id:long}/close-now"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/menus/{v.World.MenuId}/close-now", Body(new { }), Ct)),
        ["POST /api/cook/menus/{id:long}/extend-deadline"] = new(Expect.NotFound, (c, v) => c.PostAsync(
            $"/api/cook/menus/{v.World.MenuId}/extend-deadline", Body(new { }), Ct)),
        ["GET /api/cook/menus/{id:long}/summary"] = new(Expect.NotFound, (c, v) => c.GetAsync($"/api/cook/menus/{v.World.MenuId}/summary", Ct)),
        ["POST /api/cook/menus/{id:long}/posts/{groupId:long}/retry"] = new(Expect.NotFound, (c, v) => c.PostAsync(
            $"/api/cook/menus/{v.World.MenuId}/posts/{v.World.GroupId}/retry", Body(new { }), Ct)),

        // Step 13: courier links and the courier's cash.
        ["GET /api/cook/menus/{id:long}/courier-links"] = new(Expect.NotFound, (c, v) => c.GetAsync($"/api/cook/menus/{v.World.MenuId}/courier-links", Ct)),
        ["POST /api/cook/menus/{id:long}/courier-links"] = new(Expect.NotFound, (c, v) => c.PostAsync(
            $"/api/cook/menus/{v.World.MenuId}/courier-links", Body(new { courierName = "x", addressIds = new[] { v.World.AddressId } }), Ct)),
        ["POST /api/cook/courier-links/{id:long}/revoke"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/courier-links/{v.CourierLinkId}/revoke", Body(new { }), Ct)),
        ["POST /api/cook/courier-links/{id:long}/payments/confirm-all"] = new(Expect.NotFound, (c, v) => c.PostAsync(
            $"/api/cook/courier-links/{v.CourierLinkId}/payments/confirm-all", Body(new { }), Ct)),
        ["POST /api/cook/courier-payments/{id:long}/confirm"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/courier-payments/{v.CourierPaymentId}/confirm", Body(new { }), Ct)),
        ["POST /api/cook/courier-payments/{id:long}/reject"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/courier-payments/{v.CourierPaymentId}/reject", Body(new { }), Ct)),

        // Orders.
        ["GET /api/cook/menus/{id:long}/orders"] = new(Expect.NotFound, (c, v) => c.GetAsync($"/api/cook/menus/{v.World.MenuId}/orders", Ct)),
        ["POST /api/cook/menus/{id:long}/orders"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/menus/{v.World.MenuId}/orders", Body(Order(v)), Ct)),
        ["GET /api/cook/orders/{id:long}"] = new(Expect.NotFound, (c, v) => c.GetAsync($"/api/cook/orders/{v.OrderId}", Ct)),
        ["PUT /api/cook/orders/{id:long}"] = new(Expect.NotFound, (c, v) => c.PutAsync($"/api/cook/orders/{v.OrderId}", Body(new
        {
            addressId = v.World.AddressId, items = new[] { new { menuItemId = v.World.PlovItemId, qty = 3 } }, paymentMethod = "cash",
        }), Ct)),
        ["POST /api/cook/orders/{id:long}/cancel"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/orders/{v.OrderId}/cancel", Body(new { }), Ct)),
        ["POST /api/cook/orders/{id:long}/ready"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/orders/{v.OrderId}/ready", Body(new { }), Ct)),
        ["POST /api/cook/orders/{id:long}/complete"] = new(Expect.NotFound, (c, v) => c.PostAsync($"/api/cook/orders/{v.OrderId}/complete", Body(new { }), Ct)),
        ["POST /api/cook/orders/{id:long}/payment"] = new(Expect.NotFound, (c, v) => c.PostAsync(
            $"/api/cook/orders/{v.OrderId}/payment", Body(new { method = "cash" }), Ct)),
        ["POST /api/cook/menus/{id:long}/addresses/{addressId:long}/cash-paid"] = new(Expect.NotFound, (c, v) => c.PostAsync(
            $"/api/cook/menus/{v.World.MenuId}/addresses/{v.World.AddressId}/cash-paid", Body(new { }), Ct)),

        // Card receipts (step 16).
        ["GET /api/cook/orders/{id:long}/receipts"] = new(Expect.NotFound, (c, v) => c.GetAsync($"/api/cook/orders/{v.OrderId}/receipts", Ct)),
        ["GET /api/cook/orders/{id:long}/receipts/{receiptId:long}/image"] = new(Expect.NotFound, (c, v) => c.GetAsync(
            $"/api/cook/orders/{v.OrderId}/receipts/{v.ReceiptId}/image", Ct)),
        ["POST /api/cook/orders/{id:long}/receipts/{receiptId:long}/confirm"] = new(Expect.NotFound, (c, v) => c.PostAsync(
            $"/api/cook/orders/{v.OrderId}/receipts/{v.ReceiptId}/confirm", Body(new { }), Ct)),
        ["POST /api/cook/orders/{id:long}/receipts/{receiptId:long}/reject"] = new(Expect.NotFound, (c, v) => c.PostAsync(
            $"/api/cook/orders/{v.OrderId}/receipts/{v.ReceiptId}/reject", Body(new { reason = "x" }), Ct)),
    };

    private static MultipartFormDataContent Photo()
    {
        var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent([1, 2, 3]), "file", "x.jpg");
        return form;
    }

    private string MiniAppToken(SeededCook cook, params string[] roles) => fixture.Services.GetRequiredService<JwtIssuer>()
        .IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, roles).Token;

    [Theory]
    [InlineData(Resource.Menu)]
    [InlineData(Resource.Order)]
    [InlineData(Resource.Customer)]
    public async Task CookAToken_RequestingCookBRow_Returns404(Resource resource)
    {
        var cookA = await ApiSeed.SeedCookAsync(fixture.Services);
        var cookB = await ApiSeed.SeedCookAsync(fixture.Services);
        var dataB = await ApiSeed.SeedCookDataAsync(fixture.Services, cookB.CookId);

        using var client = fixture.CreateClient(MiniAppToken(cookA, Roles.Customer, Roles.Cook));
        var response = await client.GetAsync(Path(resource, dataB), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(Resource.Menu)]
    [InlineData(Resource.Order)]
    [InlineData(Resource.Customer)]
    public async Task CookAToken_RequestingOwnRow_Returns200(Resource resource)
    {
        var cookA = await ApiSeed.SeedCookAsync(fixture.Services);
        var dataA = await ApiSeed.SeedCookDataAsync(fixture.Services, cookA.CookId);

        using var client = fixture.CreateClient(MiniAppToken(cookA, Roles.Customer, Roles.Cook));
        var response = await client.GetAsync(Path(resource, dataA), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public void EveryCookEndpoint_HasAnIsolationProbe()
    {
        var mapped = fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/cook", StringComparison.Ordinal) == true)
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["ANY"])
                .Select(method => $"{method} {endpoint.RoutePattern.RawText}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        var missing = mapped.Except(Probes.Keys).ToList();
        var stale = Probes.Keys.Except(mapped).ToList();
        Assert.True(missing.Count == 0, "No isolation probe for:\n" + string.Join('\n', missing));
        Assert.True(stale.Count == 0, "Probe for an unmapped route:\n" + string.Join('\n', stale));
    }

    /// <summary>Cook A probes every endpoint at cook B's rows: 404 for B's ids, none of B's data anywhere, nothing of B changes.</summary>
    [Fact]
    public async Task AnotherCooksRows_AreInvisibleOnEveryEndpoint()
    {
        var victim = await SeedVictimAsync(fixture);
        using var attacker = await CookApi.CreateAsync(fixture);
        var before = await SnapshotAsync(fixture.Services, victim);

        foreach (var (route, probe) in Probes)
        {
            using var response = await probe.Send(attacker.Client, victim);
            var body = await response.Content.ReadAsStringAsync(Ct);
            if (probe.Expect == Expect.NotFound)
            {
                Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{route}: expected 404, got {(int)response.StatusCode} {body}");
            }

            Assert.True((int)response.StatusCode < 500, $"{route}: {(int)response.StatusCode} {body}");
            Assert.False(body.Contains(Sentinel, StringComparison.Ordinal), $"{route} leaked cook B's data: {body}");
        }

        Assert.Equal(before, await SnapshotAsync(fixture.Services, victim));
    }

    /// <summary>Cook B: the customer world, an order, a phone customer with a personal address, delivery terms with a kitchen point and pickup; names carry the sentinel.</summary>
    internal static async Task<Victim> SeedVictimAsync(ApiPostgresFixture fixture)
    {
        var services = fixture.Services;
        var world = await CustomerApi.SeedWorldAsync(services, plovLimit: 10);
        var (customer, orderId) = await DeadlineWorld.OrderAsync(fixture, world, $"{Sentinel}-customer", comment: $"{Sentinel}-comment");
        await CustomerApi.SetTermsAsync(services, world.Cook.CookId, terms =>
        {
            terms.Mode = Domain.Delivery.DeliveryMode.Distance;
            terms.BaseFee = 7_000;
            terms.PerKmFee = 1_000;
            terms.KitchenLat = 41.2999;
            terms.KitchenLng = 69.2999;
            terms.PickupEnabled = true;
            terms.PickupText = $"{Sentinel}-pickup";
        });
        using var cookB = fixture.CreateClient(CustomerApi.CookToken(services, world.Cook));
        using var phoneCustomer = await cookB.PostAsync("/api/cook/customers", Body(new { name = $"{Sentinel}-phone", phone = "90 777 66 55" }), Ct);
        var phoneCustomerId = (await phoneCustomer.Content.ReadFromJsonAsync<CookCustomerResponse>(CookApi.Json, Ct))!.Id;
        using var home = await cookB.PostAsync(
            $"/api/cook/customers/{phoneCustomerId}/addresses", Body(new { name = "Uy", addressText = $"{Sentinel}-home" }), Ct);
        var homeId = (await home.Content.ReadFromJsonAsync<PersonalAddressResponse>(CookApi.Json, Ct))!.Id;

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        await db.Addresses.IgnoreQueryFilters().Where(row => row.CookId == world.Cook.CookId && row.Kind == AddressKind.Shared)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Name, row => Sentinel + "-" + row.Name), Ct);
        await db.Dishes.IgnoreQueryFilters().Where(row => row.CookId == world.Cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Name, row => Sentinel + "-" + row.Name), Ct);
        await db.DishSets.IgnoreQueryFilters().Where(row => row.CookId == world.Cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Name, row => Sentinel + "-" + row.Name), Ct);
        await db.TgGroups.IgnoreQueryFilters().Where(row => row.CookId == world.Cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Title, row => Sentinel + "-" + row.Title), Ct);

        // Step 13: a courier link of B's menu with the courier's pending cash for B's order.
        var link = new Domain.Delivery.CourierLink
        {
            CookId = world.Cook.CookId, MenuId = world.MenuId, CourierName = $"{Sentinel}-courier", AddressIds = [world.AddressId],
            Token = Domain.Delivery.CourierLinkRules.NewToken(), ExpiresAt = DateTimeOffset.UtcNow.AddHours(1), CreatedAt = DateTimeOffset.UtcNow,
        };
        db.CourierLinks.Add(link);
        await db.SaveChangesAsync(Ct);
        var payment = new Domain.Finance.Payment
        {
            CookId = world.Cook.CookId, CookCustomerId = customer.ProfileId!.Value, Amount = 1_000, Method = Domain.Finance.PaymentMethod.Cash,
            Status = Domain.Finance.PaymentStatus.Pending, CourierLinkId = link.Id, OrderId = orderId,
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync(Ct);
        var receiptId = await Receipts.ReceiptSeed.AddAsync(services, world.Cook.CookId, customer.ProfileId!.Value, orderId, customer.UserId);
        // Cook bonuses: B's catalog bonus, its name carrying the sentinel.
        var bonus = new Domain.Menus.BonusItem { CookId = world.Cook.CookId, Name = $"{Sentinel}-bonus" };
        db.BonusItems.Add(bonus);
        await db.SaveChangesAsync(Ct);
        return new Victim(world, orderId, customer.ProfileId!.Value, phoneCustomerId, homeId, link.Id, payment.Id, receiptId, bonus.Id);
    }

    internal static async Task<string> SnapshotAsync(IServiceProvider services, Victim victim)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var cookId = victim.World.Cook.CookId;
        var addresses = await db.Addresses.IgnoreQueryFilters().AsNoTracking().Where(row => row.CookId == cookId).OrderBy(row => row.Id)
            .Select(row => $"{row.Name}|{row.AddressText}|{row.Active}").ToListAsync(Ct);
        var order = await db.Orders.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == victim.OrderId, Ct);
        var menu = await db.DailyMenus.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == victim.World.MenuId, Ct);
        var items = await db.DailyMenuItems.IgnoreQueryFilters().AsNoTracking().Where(row => row.MenuId == menu.Id).OrderBy(row => row.Id)
            .Select(row => $"{row.Price}|{row.PortionLimit}|{row.SoldOut}").ToListAsync(Ct);
        var dishes = await db.Dishes.IgnoreQueryFilters().AsNoTracking().Where(row => row.CookId == cookId).OrderBy(row => row.Id)
            .Select(row => $"{row.Name}|{row.Archived}|{row.PhotoKey}").ToListAsync(Ct);
        var sets = await db.DishSets.IgnoreQueryFilters().AsNoTracking().Where(row => row.CookId == cookId).OrderBy(row => row.Id)
            .Select(row => $"{row.Name}|{row.Price}|{row.Archived}|{row.PhotoKey}").ToListAsync(Ct);
        var setItems = await db.DishSetItems.IgnoreQueryFilters().AsNoTracking().Where(row => row.CookId == cookId).OrderBy(row => row.Id)
            .Select(row => $"{row.SetId}|{row.DishId}|{row.Qty}").ToListAsync(Ct);
        var bonuses = await db.BonusItems.IgnoreQueryFilters().AsNoTracking().Where(row => row.CookId == cookId).OrderBy(row => row.Id)
            .Select(row => $"{row.Name}|{row.Archived}|{row.PhotoKey}").ToListAsync(Ct);
        var terms = await db.DeliveryTerms.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.CookId == cookId, Ct);
        var groups = await db.TgGroups.IgnoreQueryFilters().AsNoTracking().Where(row => row.CookId == cookId).OrderBy(row => row.Id)
            .Select(row => $"{row.Language}").ToListAsync(Ct);
        var customers = await db.CookCustomers.IgnoreQueryFilters().AsNoTracking().Where(row => row.CookId == cookId).OrderBy(row => row.Id)
            .Select(row => $"{row.DefaultAddressId}").ToListAsync(Ct);
        var payments = string.Join(';', await db.Payments.IgnoreQueryFilters().Where(row => row.CookId == cookId).OrderBy(row => row.Id)
            .Select(row => $"{row.Id}|{row.Status}|{row.Amount}").ToListAsync(Ct));
        var links = string.Join(';', await db.CourierLinks.IgnoreQueryFilters().Where(row => row.CookId == cookId).OrderBy(row => row.Id)
            .Select(row => $"{row.Id}|{row.Token}|{row.RevokedAt}").ToListAsync(Ct));
        var receipts = string.Join(';', await db.PaymentReceipts.IgnoreQueryFilters().Where(row => row.CookId == cookId).OrderBy(row => row.Id)
            .Select(row => $"{row.Id}|{row.Status}|{row.RejectReason}").ToListAsync(Ct));
        return string.Join(';', addresses) + $"#{order.Status}|{order.Total}|{order.PaidStatus}|{order.AddressId}"
            + $"#{menu.Status}|{menu.DeadlineAt}#" + string.Join(';', items) + "#" + string.Join(';', dishes) + "#" + string.Join(';', sets) + "#" + string.Join(';', setItems) + "#" + string.Join(';', bonuses)
            + $"#{terms.Mode}|{terms.FixedFee}|{terms.PickupText}|{terms.ConfiguredAt}#" + string.Join(';', groups) + "#" + string.Join(';', customers) + $"#{payments}#{links}#{receipts}";
    }

    [Fact]
    public async Task CustomerToken_OnCookEndpoint_Returns403()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var data = await ApiSeed.SeedCookDataAsync(fixture.Services, cook.CookId);

        using var client = fixture.CreateClient(MiniAppToken(cook, Roles.Customer));
        var response = await client.GetAsync(Path(Resource.Menu, data), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AdminToken_OnCookEndpoint_Returns403()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var data = await ApiSeed.SeedCookDataAsync(fixture.Services, cook.CookId);
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var token = fixture.Services.GetRequiredService<JwtIssuer>().IssueAdmin(admin.UserId, admin.TelegramId, Roles.Owner).Token;

        using var client = fixture.CreateClient(token);
        var response = await client.GetAsync(Path(Resource.Menu, data), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
