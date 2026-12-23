using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Api.Courier;
using Preppa.Api.Deadlines;
using Preppa.Api.Tests.Customers;
using Preppa.Domain.Finance;
using Preppa.Domain.Orders;
using Preppa.Domain.Users;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Courier;

/// <summary>
/// One amount of cash to collect and one list of courier stops everywhere: the summary (screen and bot message), the
/// cook's courier screen, the courier's page and the reconciliation. Cash is what is left of a cash order after its
/// payments; a taxi order never rides with a courier.
/// </summary>
public sealed class CashToCollectTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task PartlyPaidOrder_OnlyTheRest_OnEveryScreen()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);
        // Dilnoza: plov 30 000 + delivery 5 000, in cash; 20 000 of it is paid. Sardor at the same address pays by card.
        using (var paid = await cook.PostAsJsonAsync($"/api/cook/customers/{world.Dilnoza.ProfileId}/payments", new
        {
            clientRequestId = Guid.NewGuid(), amount = 20_000, method = "cash",
        }, Ct))
        {
            Assert.True(paid.IsSuccessStatusCode, await paid.Content.ReadAsStringAsync(Ct));
        }

        var (_, token) = await world.LinkAsync(Services, world.ItParkId);

        var stop = (await SummaryAsync(cook, world)).Addresses.Single(address => address.AddressId == world.ItParkId);
        Assert.Equal((2, 70_000L, 15_000L), (stop.Orders, stop.Total, stop.Cash));
        var text = ItParkBlock(await DeliveryTextAsync(world));
        Assert.Contains("15 000", text);
        Assert.DoesNotContain("35 000", text);

        var screen = await CourierScreenAsync(cook, world);
        Assert.Equal(15_000, screen.Addresses.Single(address => address.Id == world.ItParkId).Cash);
        Assert.Equal(15_000, Assert.Single(screen.Links).Expected);

        using var courier = CourierWorld.Client(fixture, token);
        var page = (await courier.GetFromJsonAsync<CourierPageResponse>("/api/courier/page", CourierWorld.Json(Services), Ct))!;
        Assert.Equal(15_000, Assert.Single(page.Stops).Cash);
    }

    /// <summary>The whole address paid: no cash line in the message, no "Hammasi to'landi" amount on the screen.</summary>
    [Fact]
    public async Task PaidAddress_HasNoCashToCollect()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);
        using (var paid = await cook.PostAsJsonAsync($"/api/cook/menus/{world.World.MenuId}/addresses/{world.ItParkId}/cash-paid", new { }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        }

        Assert.Equal(0, (await SummaryAsync(cook, world)).Addresses.Single(address => address.AddressId == world.ItParkId).Cash);
        Assert.Equal(0, (await CourierScreenAsync(cook, world)).Addresses.Single(address => address.Id == world.ItParkId).Cash);
        Assert.DoesNotContain("35 000", ItParkBlock(await DeliveryTextAsync(world)));
    }

    /// <summary>
    /// Before the close nothing is in the ledger yet: a transfer the cook confirmed is what was paid. An order moved to cash
    /// after it owes only what the transfer does not cover.
    /// </summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 30_000)]
    public async Task OpenMenu_AConfirmedReceiptCountsAsPaid(int plov, long expected)
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 10);
        var (sardor, orderId) = await OrderAsync(fixture, world, "Sardor", payment: "card");
        await CourierWorld.WithDbAsync(Services, world.Cook.CookId, async db =>
        {
            db.PaymentReceipts.Add(new PaymentReceipt
            {
                CookId = world.Cook.CookId, CookCustomerId = sardor.ProfileId!.Value, OrderId = orderId, Status = ReceiptStatus.Confirmed,
                AmountAtUpload = 35_000, ConfirmedAmount = 35_000, ObjectKey = $"receipts/{Guid.NewGuid():N}", KeyId = "test", SizeBytes = 1,
                ClientRequestId = Guid.NewGuid(), UploadedBy = sardor.UserId, DecidedBy = world.Cook.OwnerUserId, DecidedAt = DateTimeOffset.UtcNow,
            });
            return await db.SaveChangesAsync(Ct);
        });
        using var cook = CookClient(fixture, world.Cook);
        using (var changed = await cook.PutAsJsonAsync($"/api/cook/orders/{orderId}", new
        {
            addressId = world.AddressId, items = new[] { new { menuItemId = world.PlovItemId, qty = plov } }, paymentMethod = "cash",
        }, Ct))
        {
            Assert.True(changed.IsSuccessStatusCode, await changed.Content.ReadAsStringAsync(Ct));
        }

        var summary = (await cook.GetFromJsonAsync<MenuSummaryResponse>($"/api/cook/menus/{world.MenuId}/summary", CourierWorld.Json(Services), Ct))!;

        Assert.Equal(expected, Assert.Single(summary.Addresses).Cash);
    }

    /// <summary>
    /// The courier screen offers only what a link takes: an address whose only order goes by taxi is not a stop, and at a
    /// mixed address the taxi order is neither counted nor its cash. So "O'zim yetkazaman" (every listed address) works.
    /// </summary>
    [Fact]
    public async Task TaxiOrders_AreNotOnTheCourierScreen_AndEveryListedAddressCanBeLinked()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        using var cook = CookClient(fixture, world.World.Cook);
        long[] taxi = [world.KamolaOrder, world.SardorOrder];
        await CourierWorld.WithDbAsync(Services, world.CookId, db => db.Orders.Where(order => taxi.Contains(order.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(order => order.Fulfillment, OrderFulfillment.Taxi)
                .SetProperty(order => order.PaymentMethod, OrderPaymentMethod.Cash), Ct));

        var screen = await CourierScreenAsync(cook, world);

        Assert.Equal(
            [(world.ItParkId, 1, 35_000L), (world.BoburHomeId, 1, 65_000L)],
            screen.Addresses.Select(address => (address.Id, address.Orders, address.Cash)));
        using var created = await cook.PostAsJsonAsync(
            $"/api/cook/menus/{world.World.MenuId}/courier-links", new { addressIds = screen.Addresses.Select(address => address.Id) }, Ct);
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync(Ct));

        // The summary still lists the taxi stop with its cash: the cook sends the taxi and collects the money.
        Assert.Contains((await SummaryAsync(cook, world)).Addresses, address => address.AddressId == world.BankId && address.Cash == 17_000);
    }

    private async Task<MenuSummaryResponse> SummaryAsync(HttpClient cook, CourierWorld world) =>
        (await cook.GetFromJsonAsync<MenuSummaryResponse>($"/api/cook/menus/{world.World.MenuId}/summary", CourierWorld.Json(Services), Ct))!;

    private async Task<CookCourierLinksResponse> CourierScreenAsync(HttpClient cook, CourierWorld world) =>
        (await cook.GetFromJsonAsync<CookCourierLinksResponse>($"/api/cook/menus/{world.World.MenuId}/courier-links", CourierWorld.Json(Services), Ct))!;

    /// <summary>The delivery message of the bot summary (<c>/summary</c> and the deadline send the same text).</summary>
    private async Task<string> DeliveryTextAsync(CourierWorld world)
    {
        await using var scope = Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<DeadlineSummary>()
            .RenderAsync(world.World.MenuId, world.CookId, Language.Uz, Ct))[^1];
    }

    private static string ItParkBlock(string delivery) =>
        delivery.ReplaceLineEndings("\n").Split("\n\n").Single(block => block.Contains("IT Park", StringComparison.Ordinal));
}
