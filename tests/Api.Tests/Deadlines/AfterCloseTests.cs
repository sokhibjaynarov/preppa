using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Api.Tests.Telegram;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Deadlines;

/// <summary>
/// After the close (step 7 decisions 2 and 5): a late phone order, cancelling a closed order, "To'landi", the summary
/// screen and "+15 daqiqa".
/// </summary>
public sealed class AfterCloseTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    // ---- Late phone order: "Qo'shimcha buyurtma", not the whole summary ----

    [Fact]
    public async Task LatePhoneOrder_ChargedWithoutBonus_CookGetsShortNoteWithKitchenTotal()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await OrderAsync(fixture, world, "Dilnoza");
        await CloseMenuAsync(Services, world);
        var summary = await CookMessagesAsync(fixture, world.Cook);
        using var cook = CookClient(fixture, world.Cook);
        var phone = await ReadAsync<CookCustomerResponse>(await PostAsync(
            cook, "/api/cook/customers", new { name = "Telefon mijoz", phone = Seed.ApiSeed.NextPhone(), addressId = world.AddressId }));

        using var response = await PostAsync(cook, $"/api/cook/menus/{world.MenuId}/orders", new
        {
            clientRequestId = Guid.NewGuid(), cookCustomerId = phone.Id, items = new[] { new { menuItemId = world.PlovItemId, qty = 2 } }, paymentMethod = "cash",
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var order = (await ReadAsync<PlacedOrderResponse>(response)).Order;
        Assert.Equal((OrderStatus.Preparing, 65_000L), (order.Status, order.Total));
        var messages = await CookMessagesAsync(fixture, world.Cook);
        var note = Assert.Single(messages.Skip(summary.Count));
        Assert.StartsWith($"Qo'shimcha buyurtma ({Today(world, Services)}): Telefon mijoz, IT Park: Plov × 2. Jami 65 000 so'm.", note);
        Assert.EndsWith("Oshxona jami endi:\nPlov × 3", note);
        var charge = await WithDbAsync(Services, db => db.LedgerEntries.IgnoreQueryFilters([TenantFilter.Name])
            .SingleAsync(entry => entry.OrderId == order.Id, Ct));
        Assert.Equal((LedgerEntryType.OrderCharge, -65_000L), (charge.Type, charge.Amount));
    }

    [Fact]
    public async Task CustomerOrder_AfterClose_Refused()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await CloseMenuAsync(Services, world);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        using var response = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));

        await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "menu_not_open");
    }

    // ---- Past the deadline, before the job has closed the menu ----

    [Fact]
    public async Task PastDeadlineNotClosed_CustomerOrderRefused_MenuStaysOpenForTheJob()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await PassDeadlineAsync(Services, world.MenuId);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        using var response = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));

        await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "deadline_passed");
        Assert.Equal(MenuStatus.Open, await MenuStatusAsync(world));
        Assert.Empty(await CookMessagesAsync(fixture, world.Cook));
    }

    [Fact]
    public async Task PastDeadlineNotClosed_CookPhoneOrder_ClosesMenuFirstThenLateOrder()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var (_, onTime) = await OrderAsync(fixture, world, "Dilnoza");
        await PassDeadlineAsync(Services, world.MenuId);
        using var cook = CookClient(fixture, world.Cook);
        var phone = await ReadAsync<CookCustomerResponse>(await PostAsync(
            cook, "/api/cook/customers", new { name = "Telefon mijoz", phone = Seed.ApiSeed.NextPhone(), addressId = world.AddressId }));

        using var response = await PostAsync(cook, $"/api/cook/menus/{world.MenuId}/orders", new
        {
            clientRequestId = Guid.NewGuid(), cookCustomerId = phone.Id, items = new[] { new { menuItemId = world.PlovItemId, qty = 1 } }, paymentMethod = "cash",
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var late = (await ReadAsync<PlacedOrderResponse>(response)).Order;
        Assert.Equal(OrderStatus.Preparing, late.Status);
        Assert.Equal(MenuStatus.Closed, await MenuStatusAsync(world));
        Assert.Empty(await CloseAsync(Services, world.Cook.CookId)); // the job finds it closed

        // The summary of the close (3 lists, without the late order), then the short late-order note.
        var messages = await CookMessagesAsync(fixture, world.Cook);
        Assert.Equal(4, messages.Count);
        Assert.Contains("Buyurtmalar: 1 ta, jami 35 000 so'm", messages[0]);
        Assert.StartsWith("Qo'shimcha buyurtma", messages[3]);
        Assert.EndsWith("Plov × 2", messages[3]);
        var charges = await WithDbAsync(Services, db => db.LedgerEntries.IgnoreQueryFilters([TenantFilter.Name, CustomerFilter.Name])
            .Where(entry => entry.CookId == world.Cook.CookId && entry.Type == LedgerEntryType.OrderCharge)
            .Select(entry => entry.OrderId!.Value).ToListAsync(Ct));
        Assert.Equal(new[] { onTime, late.Id }.Order(), charges.Order());
    }

    [Fact]
    public async Task PastDeadlineNotClosed_CookCancel_ClosesMenuFirstThenReversesTheCharge()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var (_, orderId) = await OrderAsync(fixture, world, "Dilnoza");
        await PassDeadlineAsync(Services, world.MenuId);
        using var cook = CookClient(fixture, world.Cook);

        using var response = await PostAsync(cook, $"/api/cook/orders/{orderId}/cancel", new { });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(MenuStatus.Closed, await MenuStatusAsync(world));
        var entries = await WithDbAsync(Services, db => db.LedgerEntries.IgnoreQueryFilters([TenantFilter.Name, CustomerFilter.Name])
            .Where(entry => entry.OrderId == orderId).OrderBy(entry => entry.Id).Select(entry => new { entry.Type, entry.Amount }).ToListAsync(Ct));
        Assert.Equal([(LedgerEntryType.OrderCharge, -35_000L), (LedgerEntryType.Adjustment, 35_000L)], entries.Select(entry => (entry.Type, entry.Amount)));
    }

    // ---- Cancel after the close: charge reversed, customer told ----

    [Fact]
    public async Task CookCancelsClosedOrder_ChargeReversed_CustomerToldByCooksBot()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var (customer, orderId) = await OrderAsync(fixture, world, "Dilnoza", canMessage: true);
        await CloseMenuAsync(Services, world);
        using var cook = CookClient(fixture, world.Cook);

        using var response = await PostAsync(cook, $"/api/cook/orders/{orderId}/cancel", new { });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(OrderStatus.Cancelled, (await ReadAsync<PlacedOrderResponse>(response)).Order.Status);
        var entries = await WithDbAsync(Services, db => db.LedgerEntries.IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => entry.OrderId == orderId).OrderBy(entry => entry.Id).Select(entry => new { entry.Type, entry.Amount }).ToListAsync(Ct));
        Assert.Equal([(LedgerEntryType.OrderCharge, -35_000L), (LedgerEntryType.Adjustment, 35_000L)], entries.Select(entry => (entry.Type, entry.Amount)));
        var told = (await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId))
            .Select(call => call.Field("text")!).Last();
        Assert.Equal($"Cook {world.Cook.BotId} {Today(world, Services)} kungi buyurtmangizni bekor qildi: Plov × 1.", told);

        using var customerClient = fixture.CreateClient(customer.Token);
        var balance = await CustomerApi.GetAsync<CustomerBalanceView>(Services, customerClient, "/api/customer/balance");
        Assert.Equal(0, balance.Debt);
    }

    [Fact]
    public async Task CookCancelsPaidClosedOrder_WhatWasPaidIsRefunded_CustomerToldTheAmount()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var (customer, orderId) = await OrderAsync(fixture, world, "Dilnoza", canMessage: true);
        await CloseMenuAsync(Services, world);
        using var cook = CookClient(fixture, world.Cook);
        using (var paid = await PostAsync(cook, $"/api/cook/orders/{orderId}/payment", new { method = "cash" }))
        {
            Assert.Equal(35_000, (await ReadAsync<CookOrderDetail>(paid)).Paid);
        }

        using var response = await PostAsync(cook, $"/api/cook/orders/{orderId}/cancel", new { });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<PlacedOrderResponse>(response);
        Assert.Equal((35_000L, 0L), (body.Refunded, body.Order.Paid));
        var entries = await WithDbAsync(Services, db => db.LedgerEntries.IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => entry.OrderId == orderId).OrderBy(entry => entry.Id).Select(entry => new { entry.Type, entry.Amount }).ToListAsync(Ct));
        Assert.Equal(
            [(LedgerEntryType.OrderCharge, -35_000L), (LedgerEntryType.Payment, 35_000L), (LedgerEntryType.Adjustment, 35_000L), (LedgerEntryType.Refund, -35_000L)],
            entries.Select(entry => (entry.Type, entry.Amount)));
        var told = (await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId)).Select(call => call.Field("text")!).Last();
        Assert.Equal($"Cook {world.Cook.BotId} {Today(world, Services)} kungi buyurtmangizni bekor qildi: Plov × 1.\n35 000 so'm sizga qaytariladi.", told);

        // The repeated cancel refunds nothing more and tells nothing more.
        using var again = await PostAsync(cook, $"/api/cook/orders/{orderId}/cancel", new { });
        Assert.Equal(0, (await ReadAsync<PlacedOrderResponse>(again)).Refunded);
        Assert.Equal(1, await WithDbAsync(Services, db => db.LedgerEntries.IgnoreQueryFilters([TenantFilter.Name])
            .CountAsync(entry => entry.OrderId == orderId && entry.Type == LedgerEntryType.Refund, Ct)));

        using var customerClient = fixture.CreateClient(customer.Token);
        Assert.Equal(0, (await CustomerApi.GetAsync<CustomerBalanceView>(Services, customerClient, "/api/customer/balance")).Debt);
    }

    [Fact]
    public async Task CookMakesPaidClosedOrderSmaller_TheExcessIsRefunded_CustomerToldTheAmount()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var (customer, orderId) = await OrderAsync(fixture, world, "Dilnoza", canMessage: true);
        await CloseMenuAsync(Services, world);
        using var cook = CookClient(fixture, world.Cook);
        object Plov(int qty) => new { addressId = world.AddressId, items = new[] { new { menuItemId = world.PlovItemId, qty } }, paymentMethod = "cash" };
        (await cook.PutAsJsonAsync($"/api/cook/orders/{orderId}", Plov(2), Ct)).Dispose(); // 65 000
        (await PostAsync(cook, $"/api/cook/orders/{orderId}/payment", new { method = "cash" })).Dispose();

        using var response = await cook.PutAsJsonAsync($"/api/cook/orders/{orderId}", Plov(1), Ct); // 35 000

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<PlacedOrderResponse>(response);
        Assert.Equal((30_000L, 35_000L, PaidStatus.Paid), (body.Refunded, body.Order.Paid, body.Order.PaidStatus));
        var told = (await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId)).Select(call => call.Field("text")!).Last();
        Assert.Equal($"Cook {world.Cook.BotId} {Today(world, Services)} kungi buyurtmangizni o'zgartirdi: Plov × 1. Summa: 65 000 so'm → 35 000 so'm.\n30 000 so'm sizga qaytariladi.", told);
        using var customerClient = fixture.CreateClient(customer.Token);
        Assert.Equal(0, (await CustomerApi.GetAsync<CustomerBalanceView>(Services, customerClient, "/api/customer/balance")).Debt);
    }

    // ---- Edit after the close (step 10): ledger difference, bonuses kept, customer told ----

    [Fact]
    public async Task CookEditsClosedOrder_DebtGrowsByTheDifference_CustomerToldOldAndNew()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var (customer, orderId) = await OrderAsync(fixture, world, "Dilnoza", canMessage: true);
        await CloseMenuAsync(Services, world);
        using var cook = CookClient(fixture, world.Cook);

        using var response = await cook.PutAsJsonAsync($"/api/cook/orders/{orderId}", new
        {
            addressId = world.AddressId, items = new[] { new { menuItemId = world.PlovItemId, qty = 2 } }, paymentMethod = "cash",
        }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(65_000, (await ReadAsync<PlacedOrderResponse>(response)).Order.Total);
        var entries = await WithDbAsync(Services, db => db.LedgerEntries.IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => entry.OrderId == orderId).OrderBy(entry => entry.Id).Select(entry => new { entry.Type, entry.Amount }).ToListAsync(Ct));
        Assert.Equal([(LedgerEntryType.OrderCharge, -35_000L), (LedgerEntryType.Adjustment, -30_000L)], entries.Select(entry => (entry.Type, entry.Amount)));
        var told = (await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId)).Select(call => call.Field("text")!).Last();
        Assert.Equal($"Cook {world.Cook.BotId} {Today(world, Services)} kungi buyurtmangizni o'zgartirdi: Plov × 2. Summa: 35 000 so'm → 65 000 so'm.", told);

        using var customerClient = fixture.CreateClient(customer.Token);
        Assert.Equal(65_000, (await CustomerApi.GetAsync<CustomerBalanceView>(Services, customerClient, "/api/customer/balance")).Debt);
    }

    [Fact]
    public async Task CookEditsClosedOrder_CustomerCannotBeMessaged_EditStillApplies()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var (customer, orderId) = await OrderAsync(fixture, world, "Dilnoza", canMessage: false);
        await CloseMenuAsync(Services, world);
        using var cook = CookClient(fixture, world.Cook);

        using var response = await cook.PutAsJsonAsync($"/api/cook/orders/{orderId}", new
        {
            addressId = world.AddressId, items = new[] { new { menuItemId = world.SaladItemId, qty = 1 } }, paymentMethod = "cash",
        }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId));
    }

    [Fact]
    public async Task CookEditsClosedOrder_OtherAddress_409()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var (_, orderId) = await OrderAsync(fixture, world, "Dilnoza");
        await CloseMenuAsync(Services, world);
        using var cook = CookClient(fixture, world.Cook);
        var other = await ReadAsync<AddressResponse>(await PostAsync(cook, "/api/cook/addresses", new { name = "Bank", lat = 41.32, lng = 69.25, deliveryFee = 0 }));

        using var response = await cook.PutAsJsonAsync($"/api/cook/orders/{orderId}", new
        {
            addressId = other.Id, items = new[] { new { menuItemId = world.PlovItemId, qty = 1 } }, paymentMethod = "cash",
        }, Ct);

        await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "order_address_locked");
    }

    // ---- "To'landi" ----

    [Fact]
    public async Task MarkPaid_Twice_OnePayment_BalanceZero_Audited()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var (customer, orderId) = await OrderAsync(fixture, world, "Dilnoza");
        using var cook = CookClient(fixture, world.Cook);
        using (var early = await PostAsync(cook, $"/api/cook/orders/{orderId}/payment", new { method = "cash" }))
        {
            await CustomerApi.AssertProblemAsync(early, HttpStatusCode.Conflict, "menu_not_closed");
        }

        await CloseMenuAsync(Services, world);
        using var customerClient = fixture.CreateClient(customer.Token);
        Assert.Equal(35_000, (await CustomerApi.GetAsync<CustomerBalanceView>(Services, customerClient, "/api/customer/balance")).Debt);

        var first = await PostAsync(cook, $"/api/cook/orders/{orderId}/payment", new { method = "cash" });
        var second = await PostAsync(cook, $"/api/cook/orders/{orderId}/payment", new { method = "cash" });

        Assert.Equal(PaidStatus.Paid, (await ReadAsync<CookOrderDetail>(first)).PaidStatus);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(0, (await CustomerApi.GetAsync<CustomerBalanceView>(Services, customerClient, "/api/customer/balance")).Debt);
        Assert.Equal(1, await WithDbAsync(Services, db => db.Payments.IgnoreQueryFilters([TenantFilter.Name])
            .CountAsync(payment => payment.CookId == world.Cook.CookId, Ct)));
        var audit = await WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .SingleAsync(entry => entry.CookId == world.Cook.CookId, Ct));
        Assert.Equal((AuditActorType.Cook, (long?)world.Cook.OwnerUserId, "payment_marked"), (audit.ActorType, audit.ActorUserId, audit.Action));
    }

    [Fact]
    public async Task AddressCashPaid_MarksUnpaidCashOrdersOnly()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var cash = await OrderAsync(fixture, world, "Dilnoza");
        var card = await OrderAsync(fixture, world, "Aziz", payment: "card");
        await CloseMenuAsync(Services, world);
        using var cook = CookClient(fixture, world.Cook);

        var first = await ReadAsync<MarkedPaidResponse>(await PostAsync(cook, $"/api/cook/menus/{world.MenuId}/addresses/{world.AddressId}/cash-paid", new { }));
        var second = await ReadAsync<MarkedPaidResponse>(await PostAsync(cook, $"/api/cook/menus/{world.MenuId}/addresses/{world.AddressId}/cash-paid", new { }));

        Assert.Equal([cash.OrderId], first.PaidOrderIds);
        Assert.Empty(second.PaidOrderIds);
        var paid = await WithDbAsync(Services, db => db.Orders.IgnoreQueryFilters([TenantFilter.Name, CustomerFilter.Name])
            .Where(order => order.MenuId == world.MenuId).ToDictionaryAsync(order => order.Id, order => order.PaidStatus, Ct));
        Assert.Equal((PaidStatus.Paid, PaidStatus.Unpaid), (paid[cash.OrderId], paid[card.OrderId]));
    }

    [Fact]
    public async Task OtherCooksOrderAndMenu_NotFound()
    {
        var mine = await CustomerApi.SeedWorldAsync(Services);
        var theirs = await CustomerApi.SeedWorldAsync(Services);
        var (_, orderId) = await OrderAsync(fixture, theirs, "Dilnoza");
        await CloseMenuAsync(Services, theirs);
        using var cook = CookClient(fixture, mine.Cook);

        using var payment = await PostAsync(cook, $"/api/cook/orders/{orderId}/payment", new { method = "cash" });
        using var address = await PostAsync(cook, $"/api/cook/menus/{theirs.MenuId}/addresses/{theirs.AddressId}/cash-paid", new { });
        using var summary = await cook.GetAsync($"/api/cook/menus/{theirs.MenuId}/summary", Ct);
        using var extend = await PostAsync(cook, $"/api/cook/menus/{theirs.MenuId}/extend-deadline", new { });
        using var cancel = await PostAsync(cook, $"/api/cook/orders/{orderId}/cancel", new { });

        Assert.All([payment, address, summary, extend, cancel], response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
    }

    // ---- The summary screen ----

    [Fact]
    public async Task SummaryEndpoint_ListsKitchenPackingDelivery_FinalAfterClose()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await OrderAsync(fixture, world, "Dilnoza", comment: "Piyozsiz");
        await OrderAsync(fixture, world, "Aziz", payment: "card", lines: [(world.SaladItemId, 2)]);
        using var cook = CookClient(fixture, world.Cook);
        var json = CustomerApi.Json(Services);

        var before = (await cook.GetFromJsonAsync<MenuSummaryResponse>($"/api/cook/menus/{world.MenuId}/summary", json, Ct))!;
        await CloseMenuAsync(Services, world);
        var after = (await cook.GetFromJsonAsync<MenuSummaryResponse>($"/api/cook/menus/{world.MenuId}/summary", json, Ct))!;

        Assert.False(before.Final);
        Assert.True(after.Final);
        Assert.Equal((2, 35_000L + 29_000L), (after.Orders, after.Total));
        Assert.Equal([("Plov", 1), ("Salat", 2)], after.Kitchen.Select(line => (line.Name, line.Qty)).OrderBy(line => line.Name));
        var address = Assert.Single(after.Addresses);
        Assert.Equal(("IT Park", "Mirzo Ulug'bek 1", "3-qavat", 35_000L), (address.Name, address.AddressText, address.Floor, address.Cash));
        Assert.Equal(["Aziz", "Dilnoza"], address.Packing.Select(order => order.CustomerName));
        Assert.Equal("Piyozsiz", address.Packing[1].Comment);
    }

    // ---- "+15 daqiqa" ----

    [Fact]
    public async Task ExtendDeadline_AddsFifteenMinutes_OnlyWhileOpen()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var deadline = DateTimeOffset.UtcNow.AddMinutes(20);
        await SetDeadlineAsync(Services, world.MenuId, deadline);
        using var cook = CookClient(fixture, world.Cook);

        var extended = await ReadAsync<MenuResponse>(await PostAsync(cook, $"/api/cook/menus/{world.MenuId}/extend-deadline", new { }));

        Assert.InRange((extended.DeadlineAt - deadline.AddMinutes(15)).Duration(), TimeSpan.Zero, TimeSpan.FromMilliseconds(1));
        await PassDeadlineAsync(Services, world.MenuId);
        using (var passed = await PostAsync(cook, $"/api/cook/menus/{world.MenuId}/extend-deadline", new { }))
        {
            await CustomerApi.AssertProblemAsync(passed, HttpStatusCode.Conflict, "not_open");
        }

        Assert.Single(await CloseAsync(Services, world.Cook.CookId));
        using var closed = await PostAsync(cook, $"/api/cook/menus/{world.MenuId}/extend-deadline", new { });
        await CustomerApi.AssertProblemAsync(closed, HttpStatusCode.Conflict, "not_open");
    }

    private async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        using (response)
        {
            return await CustomerApi.ReadAsync<T>(Services, response);
        }
    }

    private Task<MenuStatus> MenuStatusAsync(CustomerWorld world) =>
        WithDbAsync(Services, db => db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.Id == world.MenuId).Select(menu => menu.Status).SingleAsync(Ct));

    /// <summary>The part of <c>GET /api/customer/balance</c> these tests read.</summary>
    private sealed record CustomerBalanceView(long Debt);
}
