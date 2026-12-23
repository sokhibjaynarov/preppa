using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Preppa.Domain.Analytics;
using Preppa.Domain.Finance;
using Preppa.Domain.Orders;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Audit;
using Preppa.Infrastructure.Orders;

namespace Preppa.Infrastructure.Tests.Orders;

/// <summary>
/// Step 10: the cook records a payment by total amount; it settles the closed orders oldest first (menu date, then id),
/// the last one possibly in part (decision 1); more than the debt is refused (decision 2); one transaction; a repeated
/// client_request_id returns the first payment.
/// </summary>
public sealed class CustomerPaymentsTests(PostgresFixture fixture)
{
    // Three closed credit orders of one customer, placed newest menu first so the ids run against the dates:
    // 1 Dec: salad + delivery = 17 000; 2 Dec: 2 salads + delivery = 29 000; 3 Dec: plov + delivery = 35 000.
    private const long Debt = 17_000 + 29_000 + 35_000;

    private readonly TestClock _clock = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TotalAmount_SettlesOldestFirst_TheLastInPart_ThenTheRestClosesIt()
    {
        var (seed, orders) = await ThreeClosedOrdersAsync();

        var first = await PayAsync(seed, 50_000);

        Assert.Null(first.Error);
        Assert.True(first.Created);
        Assert.Equal(
            [(orders.Dec1, 17_000L, true), (orders.Dec2, 29_000L, true), (orders.Dec3, 4_000L, false)],
            first.Allocations.Select(line => (line.OrderId, line.Amount, line.Settles)));
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            var paid = await db.Orders.ToDictionaryAsync(order => order.Id, order => order.PaidStatus, Ct);
            Assert.Equal((PaidStatus.Paid, PaidStatus.Paid, PaidStatus.Unpaid), (paid[orders.Dec1], paid[orders.Dec2], paid[orders.Dec3]));
            Assert.Equal(Debt - 50_000, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], Ct)).Total);
            Assert.Equal(3, await db.LedgerEntries.CountAsync(entry => entry.PaymentId == first.Payment!.Id, Ct));
            Assert.Equal(31_000, (await CustomerPayments.UnpaidOrdersAsync(db, seed.Customers[0], Ct)).Single().Remaining);
        }

        var rest = await PayAsync(seed, 31_000);

        Assert.Equal([(orders.Dec3, 31_000L, true)], rest.Allocations.Select(line => (line.OrderId, line.Amount, line.Settles)));
        await using var after = fixture.CreateContext(seed.CookId);
        Assert.Equal(PaidStatus.Paid, (await after.Orders.SingleAsync(order => order.Id == orders.Dec3, Ct)).PaidStatus);
        Assert.Equal(2, await after.LedgerEntries.CountAsync(entry => entry.OrderId == orders.Dec3 && entry.Type == LedgerEntryType.Payment, Ct));
        Assert.Equal(0, (await CustomerDebt.ComputeAsync(after, seed.Customers[0], Ct)).Total);
        Assert.Empty(await CustomerPayments.UnpaidOrdersAsync(after, seed.Customers[0], Ct));
    }

    [Fact]
    public async Task MoreThanTheDebt_IsRefused_NothingWritten()
    {
        var (seed, _) = await ThreeClosedOrdersAsync();

        var result = await PayAsync(seed, Debt + 1);

        Assert.Equal(CustomerPaymentError.ExceedsDebt, result.Error);
        Assert.Equal(Debt, result.MaxAmount);
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(0, await db.Payments.CountAsync(Ct));
        Assert.Equal(0, await db.AuditLog.CountAsync(Ct));
    }

    [Fact]
    public async Task OrdersOfAnOpenMenu_AreNotPayableYet()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null);
        _clock.Now = OrderSeed.Now;
        await DebtSeed.PlaceAsync(fixture, seed, _clock, seed.MenuId, seed.Customers[0], [new(seed.SaladItemId, 1)], OrderPaymentMethod.Card, Ct);

        var result = await PayAsync(seed, 1_000);

        Assert.Equal((CustomerPaymentError.ExceedsDebt, (long?)0), (result.Error, result.MaxAmount));
    }

    [Theory]
    [InlineData(0, PaymentMethod.Cash, null, CustomerPaymentError.InvalidAmount)]
    [InlineData(-5, PaymentMethod.Cash, null, CustomerPaymentError.InvalidAmount)]
    [InlineData(1_000, PaymentMethod.Click, null, CustomerPaymentError.InvalidMethod)]
    [InlineData(1_000, PaymentMethod.Cash, 201, CustomerPaymentError.InvalidNote)]
    public async Task InvalidRequests_AreRefused(long amount, PaymentMethod method, int? noteLength, CustomerPaymentError expected)
    {
        var (seed, _) = await ThreeClosedOrdersAsync();

        var result = await PayAsync(seed, amount, method: method, note: noteLength is int n ? new string('x', n) : null);

        Assert.Equal(expected, result.Error);
    }

    [Fact]
    public async Task SameRequestTwice_OnePayment_SameAnswer()
    {
        var (seed, _) = await ThreeClosedOrdersAsync();
        var id = Guid.NewGuid();

        var first = await PayAsync(seed, 20_000, id, note: "  naqd, kuryer orqali ");
        var second = await PayAsync(seed, 20_000, id);

        Assert.True(first.Created);
        Assert.False(second.Created);
        Assert.Equal(first.Payment!.Id, second.Payment!.Id);
        Assert.Equal(first.Allocations, second.Allocations);
        await using var db = fixture.CreateContext(seed.CookId);
        var payment = await db.Payments.SingleAsync(Ct);
        Assert.Equal(("naqd, kuryer orqali", PaymentStatus.Confirmed, (long?)seed.OwnerUserId, (Guid?)id), (payment.Note, payment.Status, payment.CreatedBy, payment.ClientRequestId));
        Assert.Equal(Debt - 20_000, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], Ct)).Total);
    }

    [Fact]
    public async Task SameRequestTwiceAtOnce_OnePayment()
    {
        var (seed, _) = await ThreeClosedOrdersAsync();
        var id = Guid.NewGuid();
        using var start = new Barrier(2);

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            start.SignalAndWait(Ct);
            return await PayAsync(seed, 20_000, id);
        }, Ct)));

        Assert.All(results, result => Assert.Null(result.Error));
        Assert.Single(results, result => result.Created);
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(1, await db.Payments.CountAsync(Ct));
        Assert.Equal(Debt - 20_000, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], Ct)).Total);
    }

    /// <summary>
    /// The answer was lost and the cook typed another amount (or method) under the same id: not a repeat. The recorded
    /// payment is named and nothing is added to it.
    /// </summary>
    [Theory]
    [InlineData(30_000, PaymentMethod.Cash)]
    [InlineData(20_000, PaymentMethod.Card)]
    public async Task SameRequestId_WithAnotherAmountOrMethod_NamesTheRecordedPayment_NothingWritten(long amount, PaymentMethod method)
    {
        var (seed, _) = await ThreeClosedOrdersAsync();
        var id = Guid.NewGuid();
        var first = await PayAsync(seed, 20_000, id);

        var second = await PayAsync(seed, amount, id, method: method);

        Assert.Equal(CustomerPaymentError.AlreadyRecorded, second.Error);
        Assert.Equal((first.Payment!.Id, 20_000L, PaymentMethod.Cash), (second.Payment!.Id, second.Payment.Amount, second.Payment.Method));
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(1, await db.Payments.CountAsync(Ct));
        Assert.Equal(Debt - 20_000, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], Ct)).Total);
    }

    /// <summary>Two amounts under one id at the same moment: one is recorded, the other learns of it.</summary>
    [Fact]
    public async Task SameRequestIdAtOnce_WithAnotherAmount_OnePayment_TheOtherIsTold()
    {
        var (seed, _) = await ThreeClosedOrdersAsync();
        var id = Guid.NewGuid();
        using var start = new Barrier(2);

        var results = await Task.WhenAll(new[] { 20_000L, 30_000L }.Select(amount => Task.Run(async () =>
        {
            start.SignalAndWait(Ct);
            return await PayAsync(seed, amount, id);
        }, Ct)));

        var recorded = Assert.Single(results, result => result.Created);
        var told = Assert.Single(results, result => result.Error == CustomerPaymentError.AlreadyRecorded);
        Assert.Equal(recorded.Payment!.Amount, told.Payment!.Amount);
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(recorded.Payment.Amount, (await db.Payments.SingleAsync(Ct)).Amount);
    }

    [Fact]
    public async Task TwoPaymentsAtOnce_OverTheDebtTogether_OneIsRefused_NoDeadlock()
    {
        var (seed, _) = await ThreeClosedOrdersAsync();
        using var start = new Barrier(2);

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            start.SignalAndWait(Ct);
            return await PayAsync(seed, 50_000);
        }, Ct)));

        Assert.Single(results, result => result.Error is null);
        Assert.Single(results, result => result.Error == CustomerPaymentError.ExceedsDebt);
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(Debt - 50_000, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], Ct)).Total);
        Assert.Equal(50_000, await db.LedgerEntries.Where(entry => entry.Type == LedgerEntryType.Payment).SumAsync(entry => entry.Amount, Ct));
    }

    [Fact]
    public async Task ALedgerWriteFails_NoPaymentAndNoPaidOrder()
    {
        var (seed, _) = await ThreeClosedOrdersAsync();

        await using (var db = fixture.CreateContext(seed.CookId, new FailOnLedgerPayment()))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => new CustomerPayments(db, _clock)
                .RecordAsync(seed.Customers[0], Guid.NewGuid(), 50_000, PaymentMethod.Cash, null, AuditActor.Cook(seed.OwnerUserId), Ct));
        }

        await using var check = fixture.CreateContext(seed.CookId);
        Assert.Equal(0, await check.Payments.CountAsync(Ct));
        Assert.All(await check.Orders.ToListAsync(Ct), order => Assert.Equal(PaidStatus.Unpaid, order.PaidStatus));
        Assert.Equal(Debt, (await CustomerDebt.ComputeAsync(check, seed.Customers[0], Ct)).Total);
    }

    [Fact]
    public async Task AuditAndOneEvent()
    {
        var (seed, _) = await ThreeClosedOrdersAsync();

        var result = await PayAsync(seed, 50_000, method: PaymentMethod.Card);

        await using var db = fixture.CreateContext(seed.CookId);
        var audit = await db.AuditLog.SingleAsync(Ct);
        Assert.Equal((AuditActorType.Cook, (long?)seed.OwnerUserId, "payment_recorded", "cook_customer"),
            (audit.ActorType, audit.ActorUserId, audit.Action, audit.Entity));
        Assert.Equal(Debt, JsonNode.Parse(audit.Before!)!["debt"]!.GetValue<long>());
        var after = JsonNode.Parse(audit.After!)!;
        Assert.Equal((Debt - 50_000, result.Payment!.Id, "card"), (after["debt"]!.GetValue<long>(), after["payment_id"]!.GetValue<long>(), after["method"]!.GetValue<string>()));
        Assert.Equal(3, after["allocations"]!.AsArray().Count);
        var analytics = await db.Events.SingleAsync(row => row.Type == EventType.PaymentMarked, Ct);
        Assert.Equal(50_000, JsonNode.Parse(analytics.Payload!)!["amount"]!.GetValue<long>());
        Assert.Equal(3, JsonNode.Parse(analytics.Payload!)!["orders"]!.GetValue<int>());
    }

    [Fact]
    public async Task AnotherCooksCustomer_IsNotFound()
    {
        var (mine, _) = await ThreeClosedOrdersAsync();
        var (theirs, _) = await ThreeClosedOrdersAsync();

        await using var db = fixture.CreateContext(mine.CookId);
        var result = await new CustomerPayments(db, _clock)
            .RecordAsync(theirs.Customers[0], Guid.NewGuid(), 1_000, PaymentMethod.Cash, null, AuditActor.Cook(mine.OwnerUserId), Ct);

        Assert.Equal(CustomerPaymentError.NotFound, result.Error);
    }

    [Fact]
    public async Task SameRequestIdForAnotherCustomer_IsRefused()
    {
        var (seed, _) = await ThreeClosedOrdersAsync(customers: 2);
        var id = Guid.NewGuid();
        Assert.Null((await PayAsync(seed, 1_000, id)).Error);

        await using var db = fixture.CreateContext(seed.CookId);
        var result = await new CustomerPayments(db, _clock)
            .RecordAsync(seed.Customers[1], id, 1_000, PaymentMethod.Cash, null, AuditActor.Cook(seed.OwnerUserId), Ct);

        Assert.Equal(CustomerPaymentError.RequestIdInUse, result.Error);
    }

    /// <summary>The order-level "To'landi" (step 7) pays what is left of a partly paid order.</summary>
    [Fact]
    public async Task OrderLevelMark_PaysTheRemainingPart()
    {
        var (seed, orders) = await ThreeClosedOrdersAsync();
        await PayAsync(seed, 5_000); // 5 000 of the 1 Dec order

        await using (var db = fixture.CreateContext(seed.CookId))
        {
            var mark = await new OrderPayments(db, _clock).MarkOrderPaidAsync(orders.Dec1, PaymentMethod.Cash, AuditActor.Cook(seed.OwnerUserId), Ct);
            Assert.Equal([orders.Dec1], mark.PaidOrderIds);
        }

        await using var check = fixture.CreateContext(seed.CookId);
        Assert.Equal(12_000, (await check.Payments.OrderByDescending(payment => payment.Id).FirstAsync(Ct)).Amount);
        Assert.Equal(Debt - 17_000, (await CustomerDebt.ComputeAsync(check, seed.Customers[0], Ct)).Total);
    }

    [Fact]
    public async Task CancelledPaidOrder_IsRefunded_TheCardAddsUpToTheDebt()
    {
        // Review finding (2026-12-05): a cancelled paid order used to leave a credit that later orders swallowed in the
        // ledger while they still showed as unpaid. Now the cancel refunds what was paid: no credit, the card adds up.
        var (seed, orders) = await ThreeClosedOrdersAsync();
        Assert.Null((await PayAsync(seed, 17_000)).Error); // Dec1 paid
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            var cancelled = await new OrderCancellation(db, _clock).CancelAsync(orders.Dec1, Ct, allowClosedMenu: true, actorUserId: seed.OwnerUserId);
            Assert.Equal((null, 17_000L), (cancelled.Error, cancelled.Refunded));
        }

        await using (var db = fixture.CreateContext(seed.CookId))
        {
            var debt = (await CustomerDebt.ComputeAsync(db, seed.Customers[0], Ct)).Total;
            Assert.Equal(Debt - 17_000, debt);
            Assert.Equal(debt, (await CustomerPayments.UnpaidOrdersAsync(db, seed.Customers[0], Ct)).Sum(order => order.Remaining));
        }

        var pay = await PayAsync(seed, Debt - 17_000); // all the rest
        Assert.Null(pay.Error);
        await using var after = fixture.CreateContext(seed.CookId);
        Assert.Equal(0, (await CustomerDebt.ComputeAsync(after, seed.Customers[0], Ct)).Total);
        Assert.Empty(await CustomerPayments.UnpaidOrdersAsync(after, seed.Customers[0], Ct));
        Assert.All(await after.Orders.Where(order => order.Status != OrderStatus.Cancelled).ToListAsync(Ct), order => Assert.Equal(PaidStatus.Paid, order.PaidStatus));
    }

    private async Task<(OrderSeed Seed, (long Dec1, long Dec2, long Dec3) Orders)> ThreeClosedOrdersAsync(int customers = 1)
    {
        _clock.Now = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: customers);
        var dec1 = await DebtSeed.AddMenuAsync(fixture, seed, new DateOnly(2026, 12, 1), Ct);
        var dec2 = await DebtSeed.AddMenuAsync(fixture, seed, new DateOnly(2026, 12, 2), Ct);
        var c = seed.Customers[0];
        var o3 = await DebtSeed.PlaceAsync(fixture, seed, _clock, seed.MenuId, c, [new(seed.PlovItemId, 1)], OrderPaymentMethod.Card, Ct);
        var o2 = await DebtSeed.PlaceAsync(fixture, seed, _clock, dec2.MenuId, c, [new(dec2.SaladItemId, 2)], OrderPaymentMethod.Card, Ct);
        var o1 = await DebtSeed.PlaceAsync(fixture, seed, _clock, dec1.MenuId, c, [new(dec1.SaladItemId, 1)], OrderPaymentMethod.Card, Ct);
        _clock.Now = seed.DeadlineAt.AddSeconds(1);
        await DebtSeed.CloseDueAsync(fixture, seed, _clock, Ct);
        return (seed, (o1.Id, o2.Id, o3.Id));
    }

    private async Task<CustomerPaymentResult> PayAsync(
        OrderSeed seed, long amount, Guid? id = null, PaymentMethod method = PaymentMethod.Cash, string? note = null)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new CustomerPayments(db, _clock)
            .RecordAsync(seed.Customers[0], id ?? Guid.NewGuid(), amount, method, note, AuditActor.Cook(seed.OwnerUserId), Ct);
    }

    /// <summary>Throws when a payment ledger entry is about to be saved: the payment row is already written in the transaction.</summary>
    private sealed class FailOnLedgerPayment : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<LedgerEntry>().Any(entry => entry.State == EntityState.Added))
            {
                throw new InvalidOperationException("Injected failure while writing the ledger.");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
