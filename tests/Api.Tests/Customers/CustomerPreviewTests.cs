using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Customers;

/// <summary>
/// The cook's "Mijoz ko'rinishi" (SPEC "Mijoz Mini App'i" 7) is a separate, read-only session: the cook's own token is
/// not a customer session at all, and the preview token (<c>POST /api/auth/miniapp/preview</c>) is refused with
/// 403 <c>cook_preview</c> by every writing <c>/api/customer</c> endpoint, whether or not the cook has a profile.
/// Endpoints are found by reflection over the routes, so a new writing endpoint is covered automatically.
/// </summary>
public sealed class CustomerPreviewTests(ApiPostgresFixture fixture)
{
    private const string PreviewUrl = "/api/auth/miniapp/preview";

    private static readonly string[] ReadMethods = ["GET", "HEAD"];

    private static CancellationToken Ct => CustomerApi.Ct;

    private IServiceProvider Services => fixture.Services;

    private sealed record PreviewToken(string Token, DateTimeOffset ExpiresAt);

    private sealed record OwnerData(long ProfileId, long OrderId);

    [Fact]
    public async Task EveryWritingCustomerEndpoint_RefusesThePreviewSession_EvenWithAProfile()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 10);
        var owner = await OwnerProfileAndOrderAsync(world); // as if a merge had given the cook a customer profile
        using var preview = fixture.CreateClient(await PreviewTokenAsync(world));
        var before = await SnapshotAsync(world, owner);

        var writes = WritingEndpoints();
        Assert.Contains("POST /api/customer/menus/{id:long}/orders", writes.Select(endpoint => $"{endpoint.Method} {endpoint.Route}"));
        foreach (var (method, route) in writes)
        {
            using var response = await SendAsync(preview, method, route, world, owner);
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {route}: {(int)response.StatusCode} {body}");
            Assert.Equal("cook_preview", JsonNode.Parse(body)?["code"]?.GetValue<string>());
        }

        Assert.Equal(before, await SnapshotAsync(world, owner));
    }

    [Fact]
    public async Task ThePreviewSession_CanRead()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var preview = fixture.CreateClient(await PreviewTokenAsync(world));

        using var me = await preview.GetAsync("/api/customer/me", Ct);
        using var menu = await preview.GetAsync($"/api/customer/menus/{world.MenuId}", Ct);
        using var days = await preview.GetAsync("/api/customer/menus/available", Ct);
        using var dishes = await preview.GetAsync("/api/customer/dishes", Ct);

        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.True(JsonNode.Parse(await me.Content.ReadAsStringAsync(Ct))!["isPreview"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.OK, menu.StatusCode);
        Assert.Equal(HttpStatusCode.OK, days.StatusCode); // the day chips in the cook's customer view
        Assert.Equal(HttpStatusCode.OK, dishes.StatusCode);
    }

    /// <summary>The cook's own token is not a customer session: it cannot read or write as a customer.</summary>
    [Fact]
    public async Task TheCooksOwnToken_IsNotACustomerSession()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await OwnerProfileAndOrderAsync(world);
        using var cook = fixture.CreateClient(await LoginTokenAsync(world.Cook));

        using var me = await cook.GetAsync("/api/customer/me", Ct);
        using var order = await CustomerApi.PlaceAsync(cook, world.MenuId, CustomerApi.OrderBody(lines: [(world.SaladItemId, 1)]));

        Assert.Equal(HttpStatusCode.Forbidden, me.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, order.StatusCode);
        Assert.Equal(0, await CustomerApi.SoldAsync(Services, world.SaladItemId));
    }

    [Fact]
    public async Task OnlyTheCookGetsAPreviewSession_AndItCannotUseTheCookPanel()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var customerClient = fixture.CreateClient(customer.Token);
        using var preview = fixture.CreateClient(await PreviewTokenAsync(world));

        using var refused = await customerClient.PostAsJsonAsync(PreviewUrl, new { }, Ct);
        using var panel = await preview.GetAsync("/api/cook/today", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, panel.StatusCode);
    }

    // ---- helpers ----

    /// <summary>Every <c>/api/customer</c> endpoint that is not a read, from the API's own route table.</summary>
    private List<(string Method, string Route)> WritingEndpoints() =>
        Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/customer", StringComparison.Ordinal) == true)
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["POST"])
                .Select(method => (Method: method, Route: endpoint.RoutePattern.RawText!)))
            .Where(endpoint => !ReadMethods.Contains(endpoint.Method))
            .OrderBy(endpoint => endpoint.Route, StringComparer.Ordinal)
            .ToList();

    /// <summary>A request that would succeed for a real customer with this profile: only the preview rule refuses it.</summary>
    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string method, string route, CustomerWorld world, OwnerData owner)
    {
        var path = route.Replace("{id:long}", (route.Contains("/menus/", StringComparison.Ordinal) ? world.MenuId : owner.OrderId)
            .ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        object body = $"{method} {route}" switch
        {
            "POST /api/customer/menus/{id:long}/orders" => CustomerApi.OrderBody(lines: [(world.SaladItemId, 1)]),
            "PUT /api/customer/orders/{id:long}" => new { items = new[] { new { menuItemId = world.SaladItemId, qty = 2 } }, paymentMethod = "cash" },
            "PATCH /api/customer/profile" => new { firstName = "Preview", remindersEnabled = true },
            _ => new { },
        };
        if (route == "/api/customer/orders/{id:long}/receipts")
        {
            // A receipt is a multipart upload: the request a real customer sends.
            return Receipts.ReceiptWorld.UploadWith(client, owner.OrderId, Receipts.ReceiptWorld.Jpeg(200, 200), Guid.NewGuid());
        }

        return client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(body) }, Ct);
    }

    private async Task<string> LoginTokenAsync(SeededCook cook)
    {
        using var anonymous = fixture.CreateClient();
        using var login = await anonymous.PostAsJsonAsync(
            "/api/auth/miniapp",
            new { botId = cook.BotId, initData = Auth.MiniAppLoginTests.SignedInitData(cook.BotToken, cook.OwnerTelegramId) },
            Ct);
        login.EnsureSuccessStatusCode();
        return JsonNode.Parse(await login.Content.ReadAsStringAsync(Ct))!["token"]!.GetValue<string>();
    }

    /// <summary>The cook signs in as usual, then asks for the read-only customer view session.</summary>
    private async Task<string> PreviewTokenAsync(CustomerWorld world)
    {
        using var cook = fixture.CreateClient(await LoginTokenAsync(world.Cook));
        using var response = await cook.PostAsJsonAsync(PreviewUrl, new { }, Ct);
        return (await CustomerApi.ReadAsync<PreviewToken>(Services, response)).Token;
    }

    private async Task<OwnerData> OwnerProfileAndOrderAsync(CustomerWorld world)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var profile = new CookCustomer { CookId = world.Cook.CookId, UserId = world.Cook.OwnerUserId, DefaultAddressId = world.AddressId };
        db.CookCustomers.Add(profile);
        await db.SaveChangesAsync(Ct);
        var order = new Order
        {
            CookId = world.Cook.CookId, MenuId = world.MenuId, CookCustomerId = profile.Id, AddressId = world.AddressId, Subtotal = 30_000,
            DeliveryFee = 5_000, Total = 35_000, PaymentMethod = OrderPaymentMethod.Cash, CreatedBy = world.Cook.OwnerUserId,
            ClientRequestId = Guid.NewGuid(),
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync(Ct);
        db.OrderItems.Add(new OrderItem { CookId = world.Cook.CookId, OrderId = order.Id, MenuItemId = world.PlovItemId, Qty = 1, UnitPrice = 30_000, LineTotal = 30_000 });
        await db.DailyMenuItems.IgnoreQueryFilters().Where(item => item.Id == world.PlovItemId)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.SoldCount, 1), Ct);
        await db.SaveChangesAsync(Ct);
        return new OwnerData(profile.Id, order.Id);
    }

    private async Task<string> SnapshotAsync(CustomerWorld world, OwnerData owner)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var orders = await db.Orders.IgnoreQueryFilters().Where(order => order.CookId == world.Cook.CookId)
            .OrderBy(order => order.Id).Select(order => $"{order.Id}:{order.Status}:{order.Total}").ToListAsync(Ct);
        var profile = await db.CookCustomers.IgnoreQueryFilters().SingleAsync(row => row.Id == owner.ProfileId, Ct);
        var name = await db.Users.IgnoreQueryFilters().Where(user => user.Id == world.Cook.OwnerUserId).Select(user => user.FirstName).SingleAsync(Ct);
        var outbox = await db.OutboxMessages.CountAsync(message => message.ChatId == world.Cook.OwnerTelegramId, Ct);
        var verifications = await db.PhoneVerificationRequests.CountAsync(request => request.UserId == world.Cook.OwnerUserId, Ct);
        return string.Join('|',
            string.Join(',', orders), profile.DefaultAddressId, profile.CanMessage, profile.RemindersEnabled, name,
            await CustomerApi.SoldAsync(Services, world.PlovItemId), await CustomerApi.SoldAsync(Services, world.SaladItemId), outbox, verifications);
    }
}
