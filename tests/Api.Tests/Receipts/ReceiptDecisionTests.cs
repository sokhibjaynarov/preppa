using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Cooks;
using Preppa.Api.Customers;
using Preppa.Api.Tests.Cooks;
using Preppa.Api.Tests.Customers;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;

namespace Preppa.Api.Tests.Receipts;

/// <summary>Step 16: the cook confirms or rejects a receipt; the ledger payment is written once, at the close or after it.</summary>
public sealed class ReceiptDecisionTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object Change(ReceiptWorld w, int plov, string payment = "card") => new
    {
        items = new[] { new { menuItemId = w.World.PlovItemId, qty = plov } },
        paymentMethod = payment,
    };

    private static object CookChange(ReceiptWorld w, int plov, string? comment = null) => new
    {
        addressId = w.World.AddressId,
        items = new[] { new { menuItemId = w.World.PlovItemId, qty = plov } },
        paymentMethod = "card",
        comment,
    };

    [Fact]
    public async Task ConfirmBeforeClose_PaysTheOrder_WritesNothing_ThenTheCloseWritesOnePayment()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();

        using (var confirm = await w.ConfirmAsync(receipt.Id))
        {
            await HttpAssert.StatusAsync(confirm, HttpStatusCode.OK);
            var body = await CustomerApi.ReadAsync<CookReceiptsResponse>(w.Services, confirm);
            Assert.Equal(PaidStatus.Paid, body.Order.PaidStatus);
            Assert.Equal((ReceiptStatus.Confirmed, 65_000L), (body.Receipts.Single().Status, body.Receipts.Single().ConfirmedAmount));
        }

        Assert.Equal(PaidStatus.Paid, (await w.OrderRowAsync()).PaidStatus);
        Assert.Empty(await w.PaymentsAsync());
        Assert.Empty(await w.LedgerAsync());
        Assert.Single(await w.CustomerMessagesAsync(), text => text.Contains("65 000", StringComparison.Ordinal));

        // A second confirm: the same answer, no second message.
        using (var again = await w.ConfirmAsync(receipt.Id))
        {
            await HttpAssert.StatusAsync(again, HttpStatusCode.OK);
        }

        Assert.Single(await w.CustomerMessagesAsync());

        // The customer can neither change nor cancel a confirmed order.
        using (var change = await w.CustomerClient.PutAsJsonAsync($"/api/customer/orders/{w.OrderId}", Change(w, 3), CookApi.Json, Ct))
        {
            await CustomerApi.AssertProblemAsync(change, HttpStatusCode.Conflict, "receipt_confirmed");
        }

        using (var cancel = await w.CustomerClient.PostAsync($"/api/customer/orders/{w.OrderId}/cancel", null, Ct))
        {
            await CustomerApi.AssertProblemAsync(cancel, HttpStatusCode.Conflict, "receipt_confirmed");
        }

        await w.CloseNowAsync();

        var payment = Assert.Single(await w.PaymentsAsync());
        Assert.Equal((65_000L, PaymentMethod.Card, PaymentStatus.Confirmed), (payment.Amount, payment.Method, payment.Status));
        Assert.Equal(w.World.Cook.OwnerUserId, payment.CreatedBy);
        Assert.Equal(0, await w.BalanceAsync());
        Assert.Equal(payment.Id, (await w.ReceiptRowsAsync()).Single().PaymentId);
        Assert.Equal(PaidStatus.Paid, (await w.OrderRowAsync()).PaidStatus);

        // "To'landi: karta" afterwards finds the order paid: no second payment.
        using (var manual = await w.CookClient.PostAsJsonAsync($"/api/cook/orders/{w.OrderId}/payment", new { method = "card" }, CookApi.Json, Ct))
        {
            await HttpAssert.StatusAsync(manual, HttpStatusCode.OK);
        }

        Assert.Single(await w.PaymentsAsync());
    }

    [Fact]
    public async Task CookShrinksAConfirmedOrder_TheCloseRefundsTheExcess()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        (await w.ConfirmAsync(receipt.Id)).Dispose();

        using (var change = await w.CookClient.PutAsJsonAsync($"/api/cook/orders/{w.OrderId}", CookChange(w, 1), CookApi.Json, Ct))
        {
            await HttpAssert.StatusAsync(change, HttpStatusCode.OK);
        }

        await w.CloseNowAsync();

        Assert.Equal(65_000, Assert.Single(await w.PaymentsAsync()).Amount);
        var ledger = await w.LedgerAsync();
        Assert.Equal(
            [(LedgerEntryType.OrderCharge, -35_000L), (LedgerEntryType.Payment, 65_000L), (LedgerEntryType.Refund, -30_000L)],
            ledger.Select(entry => (entry.Type, entry.Amount)));
        Assert.Equal(0, await w.BalanceAsync());
        Assert.Equal(PaidStatus.Paid, (await w.OrderRowAsync()).PaidStatus);
    }

    [Fact]
    public async Task CookChangesAConfirmedOrderBeforeTheClose_TheCustomerHearsTheNewSum_AndWhatComesBack()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        (await w.ConfirmAsync(receipt.Id)).Dispose();
        var seen = (await w.CustomerMessagesAsync()).Count;

        Assert.Equal((35_000L, 30_000L), await ChangeByCookAsync(w, CookChange(w, 1)));
        Assert.EndsWith("o'zgartirdi: Plov × 1. Summa: 65 000 so'm → 35 000 so'm.\n30 000 so'm sizga qaytariladi.", Assert.Single(await TextsAfterAsync(w, seen)), StringComparison.Ordinal);
        Assert.Empty(await w.LedgerAsync()); // the close writes the payment and the refund

        // The same sum: nothing more comes back, and there is nothing to tell.
        Assert.Equal((35_000L, 0L), await ChangeByCookAsync(w, CookChange(w, 1, "Piyozsiz")));
        Assert.Single(await TextsAfterAsync(w, seen));

        // The last thing the customer read must not stay "30 000 so'm comes back" once it does not.
        Assert.Equal((95_000L, 0L), await ChangeByCookAsync(w, CookChange(w, 3)));
        var texts = await TextsAfterAsync(w, seen);
        Assert.Equal(2, texts.Count);
        Assert.EndsWith("Plov × 3. Summa: 35 000 so'm → 95 000 so'm.", texts[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task CookChangesAnOrderBeforeTheClose_WithNoConfirmedReceipt_TellsNobody()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        Assert.Equal((95_000L, 0L), await ChangeByCookAsync(w, CookChange(w, 3)));
        await w.UploadOkAsync();
        Assert.Equal((35_000L, 0L), await ChangeByCookAsync(w, CookChange(w, 1)));

        Assert.Empty(await w.CustomerMessagesAsync());
    }

    private static async Task<(long Total, long Refunded)> ChangeByCookAsync(ReceiptWorld w, object change)
    {
        using var response = await w.CookClient.PutAsJsonAsync($"/api/cook/orders/{w.OrderId}", change, CookApi.Json, Ct);
        var body = await CustomerApi.ReadAsync<PlacedOrderResponse>(w.Services, response);
        return (body.Order.Total, body.Refunded);
    }

    /// <summary>The bot messages the customer got after the first <paramref name="seen"/> ones, as they read them.</summary>
    private static async Task<List<string>> TextsAfterAsync(ReceiptWorld w, int seen) =>
        [.. (await w.CustomerMessagesAsync()).Skip(seen).Select(payload => JsonNode.Parse(payload)!["text"]!.GetValue<string>())];

    [Fact]
    public async Task CookGrowsAConfirmedOrder_TheDifferenceStaysOwed()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        (await w.ConfirmAsync(receipt.Id)).Dispose();

        using (var change = await w.CookClient.PutAsJsonAsync($"/api/cook/orders/{w.OrderId}", CookChange(w, 3), CookApi.Json, Ct))
        {
            await HttpAssert.StatusAsync(change, HttpStatusCode.OK);
        }

        await w.CloseNowAsync();

        Assert.Equal(65_000, Assert.Single(await w.PaymentsAsync()).Amount);
        Assert.Equal(-30_000, await w.BalanceAsync());
        Assert.Equal(PaidStatus.Unpaid, (await w.OrderRowAsync()).PaidStatus);
    }

    [Fact]
    public async Task CookCancelsAConfirmedOrderBeforeTheClose_RefundIsShown_NothingInTheLedger()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        Assert.Equal(0, (await w.CookReceiptsAsync()).Order.ReceiptPaid); // waiting: nothing paid yet
        (await w.ConfirmAsync(receipt.Id)).Dispose();

        // Before the cancel, the panel already knows what it would give back ("X so'm mijozga qaytariladi").
        var before = (await w.CookReceiptsAsync()).Order;
        Assert.Equal((0L, 65_000L), (before.Paid, before.ReceiptPaid));

        using var cancel = await w.CookClient.PostAsJsonAsync($"/api/cook/orders/{w.OrderId}/cancel", new { }, CookApi.Json, Ct);
        await HttpAssert.StatusAsync(cancel, HttpStatusCode.OK);
        var body = await CustomerApi.ReadAsync<PlacedOrderResponse>(w.Services, cancel);

        Assert.Equal(65_000, body.Refunded);
        Assert.Equal(0, body.Order.ReceiptPaid);
        Assert.Equal((OrderStatus.Cancelled, PaidStatus.Unpaid), (body.Order.Status, body.Order.PaidStatus));
        Assert.Empty(await w.LedgerAsync());
        Assert.Contains(await w.CustomerMessagesAsync(), text => text.Contains("65 000", StringComparison.Ordinal) && text.Contains("qaytariladi", StringComparison.Ordinal));

        await w.CloseNowAsync();
        Assert.Empty(await w.PaymentsAsync());
        Assert.Equal(0, await w.BalanceAsync());
    }

    [Fact]
    public async Task ConfirmAfterClose_PaysWhatIsLeft_Once_WhicheverComesFirst()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        await w.CloseNowAsync();

        using (var confirm = await w.ConfirmAsync(receipt.Id))
        {
            await HttpAssert.StatusAsync(confirm, HttpStatusCode.OK);
        }

        var payment = Assert.Single(await w.PaymentsAsync());
        Assert.Equal((65_000L, PaymentMethod.Card), (payment.Amount, payment.Method));
        Assert.Equal(payment.Id, (await w.ReceiptRowsAsync()).Single().PaymentId);
        Assert.Equal(0, await w.BalanceAsync());

        (await w.ConfirmAsync(receipt.Id)).Dispose();
        (await w.CookClient.PostAsJsonAsync($"/api/cook/orders/{w.OrderId}/payment", new { method = "card" }, CookApi.Json, Ct)).Dispose();
        Assert.Single(await w.PaymentsAsync());

        // The other order: "To'landi: karta" first, then the receipt is confirmed with no payment of its own.
        using var other = await ReceiptWorld.CreateAsync(fixture);
        var second = await other.UploadOkAsync();
        await other.CloseNowAsync();
        (await other.CookClient.PostAsJsonAsync($"/api/cook/orders/{other.OrderId}/payment", new { method = "card" }, CookApi.Json, Ct)).Dispose();
        using (var confirm = await other.ConfirmAsync(second.Id))
        {
            await HttpAssert.StatusAsync(confirm, HttpStatusCode.OK);
        }

        Assert.Single(await other.PaymentsAsync());
        var row = (await other.ReceiptRowsAsync()).Single();
        Assert.Equal((ReceiptStatus.Confirmed, (long?)null), (row.Status, row.PaymentId));
    }

    [Fact]
    public async Task ConfirmedReceiptOnAnOrderOfNothingAtTheClose_WritesNothing()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        (await w.ConfirmAsync(receipt.Id)).Dispose();
        // No price or fee can be 0 today; an order from before 19-qadam could be covered whole by its bonus.
        await w.DbAsync(db => db.Orders.IgnoreQueryFilters().Where(order => order.Id == w.OrderId).ExecuteUpdateAsync(
            set => set.SetProperty(order => order.Discount, 65_000L).SetProperty(order => order.Total, 0L), Ct));

        await w.CloseNowAsync();

        Assert.Empty(await w.PaymentsAsync());
        Assert.Empty(await w.LedgerAsync());
        Assert.Equal(0, await w.BalanceAsync());
    }

    [Fact]
    public async Task ConfirmAfterAPartPayment_WritesOnlyTheRest()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        await w.CloseNowAsync();
        using (var part = await w.CookClient.PostAsJsonAsync(
            $"/api/cook/customers/{w.Customer.ProfileId}/payments", new { clientRequestId = Guid.NewGuid(), amount = 20_000, method = "cash" }, CookApi.Json, Ct))
        {
            Assert.True(part.IsSuccessStatusCode, await part.Content.ReadAsStringAsync(Ct));
        }

        using (var confirm = await w.ConfirmAsync(receipt.Id))
        {
            await HttpAssert.StatusAsync(confirm, HttpStatusCode.OK);
        }

        Assert.Equal([(20_000L, PaymentMethod.Cash), (45_000L, PaymentMethod.Card)], (await w.PaymentsAsync()).Select(payment => (payment.Amount, payment.Method)));
        Assert.Equal(45_000, (await w.LedgerAsync()).Last(entry => entry.Type == LedgerEntryType.Payment).Amount);
        Assert.Equal(45_000, Assert.Single((await w.CookReceiptsAsync()).Receipts).ConfirmedAmount);
        Assert.Contains("qabul qilindi: 45 000", (await w.CustomerMessagesAsync())[^1], StringComparison.Ordinal);
        Assert.Equal(0, await w.BalanceAsync());
        Assert.Equal(PaidStatus.Paid, (await w.OrderRowAsync()).PaidStatus);
    }

    [Fact]
    public async Task SetOrder_TotalChangedSinceUpload_IsFlaggedForTheCook()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var sets = await SetWorld.AddLunchSetAsync(w.Services, w.World);
        object Sets(int qty) => new { items = new[] { new { menuItemId = sets.SetRowId, qty } }, paymentMethod = "card" };
        using (var toSet = await w.CustomerClient.PutAsJsonAsync($"/api/customer/orders/{w.OrderId}", Sets(1), CookApi.Json, Ct))
        {
            await HttpAssert.StatusAsync(toSet, HttpStatusCode.OK);
        }

        await w.UploadOkAsync();
        Assert.False(Assert.Single((await w.CookReceiptsAsync()).Receipts).AmountChanged);
        using (var more = await w.CustomerClient.PutAsJsonAsync($"/api/customer/orders/{w.OrderId}", Sets(2), CookApi.Json, Ct))
        {
            await HttpAssert.StatusAsync(more, HttpStatusCode.OK);
        }

        var view = await w.CookReceiptsAsync();
        var item = Assert.Single(view.Receipts);
        Assert.True(item.AmountChanged);
        Assert.Equal((SetWorld.SetPrice + 5_000, 2 * SetWorld.SetPrice + 5_000), (item.AmountAtUpload, view.Order.Total));
    }

    [Fact]
    public async Task ParallelConfirmAndManualMark_CreateOnePayment()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        await w.CloseNowAsync();

        var calls = new List<Task<HttpResponseMessage>>();
        for (var i = 0; i < 3; i++)
        {
            calls.Add(w.ConfirmAsync(receipt.Id));
            calls.Add(w.CookClient.PostAsJsonAsync($"/api/cook/orders/{w.OrderId}/payment", new { method = "card" }, CookApi.Json, Ct));
        }

        foreach (var response in await Task.WhenAll(calls))
        {
            using (response)
            {
                Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
            }
        }

        Assert.Single(await w.PaymentsAsync());
        Assert.Equal(0, await w.BalanceAsync());
        Assert.Single(await w.CustomerMessagesAsync(), text => text.Contains("65 000", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Reject_LetsTheCustomerTryAgain_AndTheHistoryShowsOnBothSides()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var first = await w.UploadOkAsync();

        using (var tooLong = await w.RejectAsync(first.Id, new string('x', 201)))
        {
            await CustomerApi.AssertProblemAsync(tooLong, HttpStatusCode.BadRequest, "reason_too_long");
        }

        using (var reject = await w.RejectAsync(first.Id, "<b>Summa</b> mos emas"))
        {
            await HttpAssert.StatusAsync(reject, HttpStatusCode.OK);
        }

        (await w.RejectAsync(first.Id, "yana")).Dispose(); // a second reject: no change, no second message
        var messages = await w.CustomerMessagesAsync();
        Assert.Single(messages, text => text.Contains("<b>Summa</b> mos emas", StringComparison.Ordinal));
        Assert.DoesNotContain(messages, text => text.Contains("parse_mode", StringComparison.Ordinal));

        var second = await w.UploadOkAsync();
        using (var confirmRejected = await w.ConfirmAsync(first.Id))
        {
            await CustomerApi.AssertProblemAsync(confirmRejected, HttpStatusCode.Conflict, "receipt_rejected");
        }

        (await w.ConfirmAsync(second.Id)).Dispose();
        using (var rejectConfirmed = await w.RejectAsync(second.Id))
        {
            await CustomerApi.AssertProblemAsync(rejectConfirmed, HttpStatusCode.Conflict, "receipt_confirmed");
        }

        var cook = await w.CookReceiptsAsync();
        Assert.Equal([ReceiptStatus.Confirmed, ReceiptStatus.Rejected], cook.Receipts.Select(item => item.Status));
        Assert.Equal("<b>Summa</b> mos emas", cook.Receipts[1].RejectReason);
        Assert.False(cook.Receipts[1].RejectedBySystem);
        var customer = await w.CustomerOrderAsync();
        Assert.Equal([second.Id, first.Id], customer.Receipts.Select(item => item.Id));
        Assert.Equal(3, customer.ReceiptAttemptsLeft);
        Assert.Equal(2, (await w.CookMessagesAsync()).Count);
    }

    [Fact]
    public async Task CustomerCancelOrMethodChange_RejectsThePendingReceipt()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        await w.UploadOkAsync();
        using (var change = await w.CustomerClient.PutAsJsonAsync($"/api/customer/orders/{w.OrderId}", Change(w, 2, "cash"), CookApi.Json, Ct))
        {
            await HttpAssert.StatusAsync(change, HttpStatusCode.OK);
        }

        Assert.Equal(ReceiptStatus.Rejected, (await w.ReceiptRowsAsync()).Single().Status);

        using var other = await ReceiptWorld.CreateAsync(fixture);
        await other.UploadOkAsync();
        (await other.CustomerClient.PostAsync($"/api/customer/orders/{other.OrderId}/cancel", null, Ct)).Dispose();
        var row = (await other.ReceiptRowsAsync()).Single();
        Assert.Equal((ReceiptStatus.Rejected, (long?)null), (row.Status, row.DecidedBy));
        Assert.Empty(await other.CustomerMessagesAsync());

        // Both sides are told it was the system, not the cook, that turned it down.
        Assert.True(Assert.Single((await other.CustomerOrderAsync()).Receipts).RejectedBySystem);
        Assert.True(Assert.Single((await w.CookReceiptsAsync()).Receipts).RejectedBySystem);
    }

    [Fact]
    public async Task AmountOrCardChangedSinceUpload_IsFlaggedForTheCook_AndConfirmUsesTheCurrentTotal()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        using (var change = await w.CustomerClient.PutAsJsonAsync($"/api/customer/orders/{w.OrderId}", Change(w, 3), CookApi.Json, Ct))
        {
            await HttpAssert.StatusAsync(change, HttpStatusCode.OK);
        }

        await w.DbAsync(db => db.Cooks.IgnoreQueryFilters().Where(cook => cook.Id == w.World.Cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(cook => cook.PaymentDetails, """{"card_number": "8600123456789012", "card_holder": "MALIKA K"}"""), Ct));

        var view = await w.CookReceiptsAsync();
        var item = view.Receipts.Single();
        Assert.True(item.AmountChanged);
        Assert.True(item.CardChanged);
        Assert.Equal((65_000L, 95_000L), (item.AmountAtUpload, view.Order.Total));
        Assert.Equal(ReceiptStatus.Pending, item.Status);

        using var confirm = await w.ConfirmAsync(receipt.Id);
        var body = await CustomerApi.ReadAsync<CookReceiptsResponse>(w.Services, confirm);
        Assert.Equal(95_000, body.Receipts.Single().ConfirmedAmount);
        Assert.Equal(ReceiptStatus.Confirmed, (await w.CookReceiptsAsync()).Order.Receipt);
    }

    /// <summary>The cook checks one sum in the bank app: that sum is accepted, or nothing is.</summary>
    [Fact]
    public async Task Confirm_OfAnAmountThatChangedMeanwhile_IsRefusedWithTheCurrentOne_NothingWritten()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        using (var change = await w.CustomerClient.PutAsJsonAsync($"/api/customer/orders/{w.OrderId}", Change(w, 3), CookApi.Json, Ct))
        {
            await HttpAssert.StatusAsync(change, HttpStatusCode.OK);
        }

        using (var stale = await w.ConfirmAsync(receipt.Id, amount: 65_000))
        {
            await AssertAmountChangedAsync(stale, 95_000);
        }

        var row = (await w.ReceiptRowsAsync()).Single();
        Assert.Equal((ReceiptStatus.Pending, (long?)null, (DateTimeOffset?)null), (row.Status, row.ConfirmedAmount, row.DecidedAt));
        Assert.Equal(PaidStatus.Unpaid, (await w.OrderRowAsync()).PaidStatus);
        Assert.Empty(await w.CustomerMessagesAsync());

        using var current = await w.ConfirmAsync(receipt.Id, amount: 95_000);
        var body = await CustomerApi.ReadAsync<CookReceiptsResponse>(w.Services, current);
        Assert.Equal((ReceiptStatus.Confirmed, 95_000L), (body.Receipts.Single().Status, body.Receipts.Single().ConfirmedAmount));
        Assert.Single(await w.CustomerMessagesAsync(), text => text.Contains("95 000", StringComparison.Ordinal));
    }

    /// <summary>The customer's change is still being written when the cook confirms: the confirm waits and sees the new total.</summary>
    [Fact]
    public async Task Confirm_WhileTheOrderIsBeingChanged_IsComparedWithTheNewAmount()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        await using var change = await HeldTransaction.BeginAsync(w.Services, db => db.Orders.IgnoreQueryFilters().Where(order => order.Id == w.OrderId)
            .ExecuteUpdateAsync(set => set.SetProperty(order => order.Subtotal, 90_000).SetProperty(order => order.Total, 95_000), Ct));

        var confirm = w.ConfirmAsync(receipt.Id, amount: 65_000);
        await change.WaitUntilBlockingAsync(confirm);
        await change.CommitAsync();

        using var refused = await confirm;
        await AssertAmountChangedAsync(refused, 95_000);
        Assert.Equal(ReceiptStatus.Pending, (await w.ReceiptRowsAsync()).Single().Status);
    }

    /// <summary>After the close the amount is the payment to be written: what is left on the order, 0 when it is paid already.</summary>
    [Fact]
    public async Task ConfirmAfterClose_TakesTheAmountThatIsLeft()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        await w.CloseNowAsync();
        using (var cash = await w.CookClient.PostAsJsonAsync(
            $"/api/cook/customers/{w.Customer.ProfileId}/payments", new { clientRequestId = Guid.NewGuid(), amount = 20_000, method = "cash" }, CookApi.Json, Ct))
        {
            Assert.True(cash.IsSuccessStatusCode, await cash.Content.ReadAsStringAsync(Ct));
        }

        using (var stale = await w.ConfirmAsync(receipt.Id, amount: 65_000))
        {
            await AssertAmountChangedAsync(stale, 45_000);
        }

        Assert.Equal(20_000, Assert.Single(await w.PaymentsAsync()).Amount);
        using (var current = await w.ConfirmAsync(receipt.Id, amount: 45_000))
        {
            await HttpAssert.StatusAsync(current, HttpStatusCode.OK);
        }

        Assert.Equal([20_000L, 45_000L], (await w.PaymentsAsync()).Select(payment => payment.Amount));
        Assert.Equal(0, await w.BalanceAsync());

        // The answer was lost and the app asks again with the same amount: accepted already.
        using (var again = await w.ConfirmAsync(receipt.Id, amount: 45_000))
        {
            await HttpAssert.StatusAsync(again, HttpStatusCode.OK);
        }

        Assert.Equal(2, (await w.PaymentsAsync()).Count);

        // Another order, marked paid by hand meanwhile: nothing is left to write.
        using var other = await ReceiptWorld.CreateAsync(fixture);
        var second = await other.UploadOkAsync();
        await other.CloseNowAsync();
        (await other.CookClient.PostAsJsonAsync($"/api/cook/orders/{other.OrderId}/payment", new { method = "card" }, CookApi.Json, Ct)).Dispose();
        using (var stale = await other.ConfirmAsync(second.Id, amount: 65_000))
        {
            await AssertAmountChangedAsync(stale, 0);
        }

        using (var current = await other.ConfirmAsync(second.Id, amount: 0))
        {
            await HttpAssert.StatusAsync(current, HttpStatusCode.OK);
        }

        Assert.Single(await other.PaymentsAsync());
    }

    [Fact]
    public async Task Confirm_WithoutABody_WorksAsBefore()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();

        using var confirm = await w.CookClient.PostAsync($"/api/cook/orders/{w.OrderId}/receipts/{receipt.Id}/confirm", null, Ct);

        await HttpAssert.StatusAsync(confirm, HttpStatusCode.OK);
        Assert.Equal(ReceiptStatus.Confirmed, (await w.ReceiptRowsAsync()).Single().Status);
    }

    private static async Task AssertAmountChangedAsync(HttpResponseMessage response, long amount)
    {
        await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "amount_changed");
        Assert.Contains($"\"amount\":{amount}", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    /// <summary>
    /// A waiting receipt's money is recorded by accepting it. The card names every such receipt, so that the same transfer is
    /// not recorded there as well: that payment would go to another order.
    /// </summary>
    [Fact]
    public async Task CustomerCard_TellsTheReceiptsThatWait_TheOldestMenuFirst_WithWhatIsLeftOnTheOrder()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture); // 65 000 on today's menu, which is open
        var today = await w.DbAsync(db => db.DailyMenus.IgnoreQueryFilters().Where(menu => menu.Id == w.World.MenuId).Select(menu => menu.Date).SingleAsync(Ct));
        var another = await CustomerApi.CustomerAsync(w.Services, w.World, firstName: "Kamola");
        var (menuId, orders) = await ClosedCardOrdersAsync(w, today.AddDays(-1), w.Customer, another);
        await AssertWaitingAsync(w);

        // Sent first, but its menu is the later one.
        var receipt = await w.UploadOkAsync();
        var ofToday = new PendingReceiptView(w.OrderId, w.World.MenuId, today, 65_000);
        await AssertWaitingAsync(w, ofToday);
        var older = await ReceiptSeed.AddAsync(w.Services, w.World.Cook.CookId, w.Customer.ProfileId!.Value, orders[0], w.Customer.UserId);
        await ReceiptSeed.AddAsync(w.Services, w.World.Cook.CookId, another.ProfileId!.Value, orders[1], another.UserId);
        var ofYesterday = new PendingReceiptView(orders[0], menuId, today.AddDays(-1), 50_000);
        await AssertWaitingAsync(w, ofYesterday, ofToday);

        // Told, never refused; and an order paid another way leaves its receipt to be decided.
        await PayAsync(w, 20_000);
        await AssertWaitingAsync(w, ofYesterday with { Remaining = 30_000 }, ofToday);
        await PayAsync(w, 30_000);
        await AssertWaitingAsync(w, ofYesterday with { Remaining = 0 }, ofToday);

        using (var accepted = await w.CookClient.PostAsJsonAsync($"/api/cook/orders/{orders[0]}/receipts/{older}/confirm", new { amount = 0 }, CookApi.Json, Ct))
        {
            await HttpAssert.StatusAsync(accepted, HttpStatusCode.OK);
        }

        await AssertWaitingAsync(w, ofToday);
        (await w.RejectAsync(receipt.Id)).Dispose();
        await AssertWaitingAsync(w);
    }

    private static async Task AssertWaitingAsync(ReceiptWorld w, params PendingReceiptView[] expected)
    {
        var card = await CustomerApi.GetAsync<CustomerDebtDetail>(w.Services, w.CookClient, $"/api/cook/customers/{w.Customer.ProfileId}/debt");
        Assert.Equal(expected, card.PendingReceipts);
    }

    private static async Task PayAsync(ReceiptWorld w, long amount)
    {
        using var response = await w.CookClient.PostAsJsonAsync(
            $"/api/cook/customers/{w.Customer.ProfileId}/payments", new { clientRequestId = Guid.NewGuid(), amount, method = "card" }, CookApi.Json, Ct);
        await HttpAssert.StatusAsync(response, HttpStatusCode.Created);
    }

    /// <summary>A menu that has closed, with a charged card order of 50 000 for each of <paramref name="customers"/>.</summary>
    private static Task<(long MenuId, List<long> OrderIds)> ClosedCardOrdersAsync(ReceiptWorld w, DateOnly date, params SeededCustomer[] customers) =>
        w.DbAsync(async db =>
        {
            var cookId = w.World.Cook.CookId;
            var menu = new DailyMenu { CookId = cookId, Date = date, DeadlineAt = DateTimeOffset.UtcNow.AddDays(-1), Status = MenuStatus.Closed };
            db.DailyMenus.Add(menu);
            await db.SaveChangesAsync(Ct);
            var orders = customers.Select(customer => new Order
            {
                CookId = cookId, MenuId = menu.Id, CookCustomerId = customer.ProfileId!.Value, CreatedBy = customer.UserId, AddressId = w.World.AddressId,
                Subtotal = 50_000, Total = 50_000, PaymentMethod = OrderPaymentMethod.Card, Status = OrderStatus.Preparing, ClientRequestId = Guid.NewGuid(),
            }).ToList();
            db.Orders.AddRange(orders);
            await db.SaveChangesAsync(Ct);
            db.LedgerEntries.AddRange(orders.Select(order => new LedgerEntry
            {
                CookId = cookId, CookCustomerId = order.CookCustomerId, OrderId = order.Id, Type = LedgerEntryType.OrderCharge, Amount = -order.Total,
            }));
            await db.SaveChangesAsync(Ct);
            return (menu.Id, orders.Select(order => order.Id).ToList());
        });

    [Fact]
    public async Task ForeignOrderOrReceipt_Is404_ForTheCook()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        using var other = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        var mine = await other.UploadOkAsync();

        foreach (var path in new[]
        {
            $"/api/cook/orders/{w.OrderId}/receipts/{receipt.Id}/confirm",
            $"/api/cook/orders/{w.OrderId}/receipts/{receipt.Id}/reject",
            $"/api/cook/orders/{other.OrderId}/receipts/{receipt.Id}/confirm", // own order, foreign receipt id
        })
        {
            using var response = await other.CookClient.PostAsJsonAsync(path, new { }, CookApi.Json, Ct);
            await HttpAssert.StatusAsync(response, HttpStatusCode.NotFound);
        }

        using (var list = await other.CookClient.GetAsync($"/api/cook/orders/{w.OrderId}/receipts", Ct))
        {
            await HttpAssert.StatusAsync(list, HttpStatusCode.NotFound);
        }

        Assert.Equal(ReceiptStatus.Pending, (await w.ReceiptRowsAsync()).Single().Status);
        Assert.Equal(ReceiptStatus.Pending, (await other.ReceiptRowsAsync()).Single(row => row.Id == mine.Id).Status);
    }
}
