using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Analytics;
using Oshpazim.Infrastructure.Audit;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Persistence.Views;
using Oshpazim.Infrastructure.Reports;

namespace Oshpazim.Infrastructure.Tests.Orders;

/// <summary>
/// Step 10 acceptance 10: a random run of orders, closes, payments by total amount, post-close edits and cancels.
/// After every step, per customer: Σ ledger = −Σ(totals of charged, not cancelled orders) + Σ payments; the single and
/// the bulk <see cref="CustomerDebt"/> agree; an unpaid order always has something left; "paid" means the payment
/// entries cover the total; a payment over the payable amount is refused and writes nothing. Step 12: every
/// <see cref="ReportEvery"/> steps the cook's report adds up to the same orders and ledger (<see cref="ReportCheckAsync"/>).
/// Step 16: card receipts the cook confirms, before the close (paid at the close) and after it (paid at once), are steps too.
/// </summary>
public sealed class DebtInvariantTests(PostgresFixture fixture)
{
    private const int Steps = 500;

    private const int ReportEvery = 50;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(10)]
    [InlineData(2026)]
    public async Task RandomRun_KeepsTheLedgerAndTheDebtConsistent(int randomSeed)
    {
        var random = new Random(randomSeed);
        var clock = new TestClock(OrderSeed.Now);
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 3);
        var day = DateOnly.FromDateTime(OrderSeed.Now.UtcDateTime).AddDays(1);
        var menu = await DebtSeed.AddMenuAsync(fixture, seed, day, Ct);
        clock.Now = menu.DeadlineAt.AddHours(-1);
        var stats = new Dictionary<string, int>();

        for (var step = 0; step < Steps; step++)
        {
            var roll = random.Next(100);
            var customer = seed.Customers[random.Next(seed.Customers.Count)];
            string op;
            if (roll < 30)
            {
                op = "place";
                OrderLine[] lines = [new(menu.SaladItemId, random.Next(0, 3)), new(menu.PlovItemId, random.Next(1, 3))];
                await using var db = fixture.CreateContext(seed.CookId);
                var result = await new OrderService(db, clock).PlaceAsync(
                    new PlaceOrderRequest(Guid.NewGuid(), menu.MenuId, customer, seed.AddressId, [.. lines.Where(line => line.Qty > 0)],
                        random.Next(2) == 0 ? OrderPaymentMethod.Card : OrderPaymentMethod.Cash, Comment: null, CreatedBy: seed.OwnerUserId),
                    Ct);
                Assert.True(result.Error is null or OrderError.AlreadyOrdered, $"step {step}: place {result.Error}");
            }
            else if (roll < 45)
            {
                op = "close";
                clock.Now = menu.DeadlineAt.AddMinutes(1);
                await DebtSeed.CloseDueAsync(fixture, seed, clock, Ct);
                day = day.AddDays(1);
                menu = await DebtSeed.AddMenuAsync(fixture, seed, day, Ct);
                clock.Now = menu.DeadlineAt.AddHours(-1);
            }
            else if (roll < 70)
            {
                op = "pay";
                await using var db = fixture.CreateContext(seed.CookId);
                var debt = await CustomerDebt.ComputeAsync(db, customer, Ct);
                var unpaid = await CustomerPayments.UnpaidOrdersAsync(db, customer, Ct);
                var payable = Math.Min(Math.Max(0, -debt.LedgerBalance), unpaid.Sum(order => order.Remaining));
                var over = random.Next(8) == 0;
                var amount = over ? payable + 1 + random.Next(10_000) : payable == 0 ? 0 : 1 + random.NextInt64(payable);
                if (amount == 0)
                {
                    continue;
                }

                var ledgerBefore = await LedgerAsync(db, customer);
                var result = await new CustomerPayments(db, clock).RecordAsync(customer, Guid.NewGuid(), amount, PaymentMethod.Cash, null, AuditActor.Cook(seed.OwnerUserId), Ct);
                if (over)
                {
                    Assert.Equal(CustomerPaymentError.ExceedsDebt, result.Error);
                    Assert.Equal(payable, result.MaxAmount);
                    await using var check = fixture.CreateContext(seed.CookId);
                    Assert.Equal(ledgerBefore, await LedgerAsync(check, customer));
                }
                else
                {
                    Assert.True(result.Error is null, $"step {step}: pay {amount} of {payable}: {result.Error}");
                    Assert.Equal(amount, result.Allocations.Sum(line => line.Amount));
                }
            }
            else if (roll < 75)
            {
                op = "receipt";
                if (!await ConfirmReceiptAsync(seed, random, clock, step))
                {
                    continue;
                }
            }
            else if (roll < 90)
            {
                op = "edit";
                var order = await PickAsync(seed, random, closedOnly: true);
                if (order is null)
                {
                    continue;
                }

                await using var db = fixture.CreateContext(seed.CookId);
                OrderLine[] lines = [new(order.Value.SaladItemId, random.Next(0, 4)), new(order.Value.PlovItemId, random.Next(1, 3))];
                var result = await new OrderService(db, clock).ChangeAsync(
                    order.Value.Id, new ChangeOrderRequest(seed.AddressId, [.. lines.Where(line => line.Qty > 0)], OrderPaymentMethod.Cash, null), Ct,
                    allowClosedMenu: true, actorUserId: seed.OwnerUserId);
                Assert.True(result.Error is null, $"step {step}: edit {result.Error}");
            }
            else
            {
                op = "cancel";
                var order = await PickAsync(seed, random, closedOnly: false);
                if (order is null)
                {
                    continue;
                }

                await using var db = fixture.CreateContext(seed.CookId);
                var result = await new OrderService(db, clock).CancelAsync(order.Value.Id, Ct, allowClosedMenu: true, actorUserId: seed.OwnerUserId);
                Assert.True(result.Error is null, $"step {step}: cancel {result.Error}");
            }

            stats[op] = stats.GetValueOrDefault(op) + 1;
            await CheckAsync(seed, $"seed {randomSeed}, step {step} ({op})");
            if (step % ReportEvery == 0)
            {
                await ReportCheckAsync(seed, day, $"seed {randomSeed}, step {step} ({op})");
            }
        }

        await ReportCheckAsync(seed, day, $"seed {randomSeed}, end");

        // The run did every kind of step.
        Assert.All(new[] { "place", "close", "pay", "receipt", "edit", "cancel" }, op => Assert.True(stats.GetValueOrDefault(op) > 5, $"{op}: {stats.GetValueOrDefault(op)}"));
    }

    /// <summary>
    /// The customer sent a card receipt for a random unpaid card order (open or closed menu) and the cook confirms it:
    /// before the close the order is only marked paid (the close writes the payment), after it what is left is paid now.
    /// </summary>
    private async Task<bool> ConfirmReceiptAsync(OrderSeed seed, Random random, TestClock clock, int step)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        var candidates = await db.Orders
            .Where(order => order.Status != OrderStatus.Cancelled && order.PaymentMethod == OrderPaymentMethod.Card && order.PaidStatus == PaidStatus.Unpaid
                && !db.PaymentReceipts.Any(receipt => receipt.OrderId == order.Id
                    && (receipt.Status == ReceiptStatus.Pending || receipt.Status == ReceiptStatus.Confirmed))
                && db.DailyMenus.Any(menu => menu.Id == order.MenuId
                    && (menu.Status == Domain.Menus.MenuStatus.Open || menu.Status == Domain.Menus.MenuStatus.Closed)))
            .OrderBy(order => order.Id)
            .Select(order => new { order.Id, order.CookCustomerId, order.Total })
            .ToListAsync(Ct);
        if (candidates.Count == 0)
        {
            return false;
        }

        var pick = candidates[random.Next(candidates.Count)];
        var receipt = new PaymentReceipt
        {
            CookId = seed.CookId,
            CookCustomerId = pick.CookCustomerId,
            OrderId = pick.Id,
            Status = ReceiptStatus.Pending,
            AmountAtUpload = pick.Total,
            ObjectKey = $"{seed.CookId}/{Guid.NewGuid():N}",
            KeyId = "1",
            SizeBytes = 10,
            ClientRequestId = Guid.NewGuid(),
            UploadedBy = seed.OwnerUserId,
            CreatedAt = clock.GetUtcNow(),
        };
        db.PaymentReceipts.Add(receipt);
        await db.SaveChangesAsync(Ct);

        await using var decide = fixture.CreateContext(seed.CookId);
        var result = await new PaymentReceipts(decide, clock).ConfirmAsync(pick.Id, receipt.Id, AuditActor.Cook(seed.OwnerUserId), null, Ct);
        Assert.True(result.Error is null, $"step {step}: confirm receipt {result.Error}");
        return true;
    }

    private static Task<long> LedgerAsync(Persistence.OshpazimDbContext db, long customer) =>
        db.LedgerEntries.Where(entry => entry.CookCustomerId == customer).SumAsync(entry => entry.Amount, Ct);

    /// <summary>A random not-cancelled order: of a closed menu only, or of any menu that is not delivered.</summary>
    private async Task<(long Id, long SaladItemId, long PlovItemId)?> PickAsync(OrderSeed seed, Random random, bool closedOnly)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        var candidates = await db.Orders
            .Where(order => order.Status != OrderStatus.Cancelled
                && db.DailyMenus.Any(menu => menu.Id == order.MenuId
                    && (menu.Status == Domain.Menus.MenuStatus.Closed || (!closedOnly && menu.Status == Domain.Menus.MenuStatus.Open))))
            .OrderBy(order => order.Id)
            .Select(order => new { order.Id, order.MenuId })
            .ToListAsync(Ct);
        if (candidates.Count == 0)
        {
            return null;
        }

        var pick = candidates[random.Next(candidates.Count)];
        var items = await db.DailyMenuItems.Where(item => item.MenuId == pick.MenuId).OrderBy(item => item.Price).Select(item => item.Id).ToListAsync(Ct);
        return (pick.Id, items[0], items[1]);
    }

    private async Task CheckAsync(OrderSeed seed, string where)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        var bulk = await CustomerDebt.ComputeManyAsync(db, Ct);
        foreach (var customer in seed.Customers)
        {
            var ledger = await LedgerAsync(db, customer);
            var orders = await db.Orders.Where(order => order.CookCustomerId == customer)
                .Select(order => new
                {
                    order.Id,
                    order.Status,
                    order.Total,
                    order.PaidStatus,
                    Charged = db.LedgerEntries.Any(entry => entry.OrderId == order.Id
                        && (entry.Type == LedgerEntryType.OrderCharge || entry.Type == LedgerEntryType.Adjustment)),
                    Payments = db.LedgerEntries.Where(entry => entry.OrderId == order.Id && entry.Type == LedgerEntryType.Payment).Sum(entry => (long?)entry.Amount) ?? 0,
                    Refunds = db.LedgerEntries.Where(entry => entry.OrderId == order.Id && entry.Type == LedgerEntryType.Refund).Sum(entry => (long?)entry.Amount) ?? 0,
                })
                .ToListAsync(Ct);
            var payments = await db.Payments.Where(payment => payment.CookCustomerId == customer).SumAsync(payment => (long?)payment.Amount, Ct) ?? 0;
            var refunds = orders.Sum(order => order.Refunds);
            var active = orders.Where(order => order.Charged && order.Status != OrderStatus.Cancelled).ToList();

            Assert.True(ledger == -active.Sum(order => order.Total) + payments + refunds, $"{where}: customer {customer} ledger {ledger}, orders {active.Sum(order => order.Total)}, payments {payments}, refunds {refunds}");
            Assert.Equal(payments, orders.Sum(order => order.Payments));

            // No customer credit, ever (owner, 2026-12-05): the balance never goes above zero and no order is paid
            // beyond its total; what a cancelled or smaller order had paid over its total went back as a refund.
            Assert.True(ledger <= 0, $"{where}: customer {customer} ledger {ledger} > 0");
            Assert.All(orders, order => Assert.True(order.Refunds <= 0, where));
            foreach (var order in orders.Where(order => order.Status == OrderStatus.Cancelled))
            {
                Assert.True(order.Payments + order.Refunds == 0, $"{where}: cancelled order {order.Id} keeps {order.Payments + order.Refunds}");
            }

            var single = await CustomerDebt.ComputeAsync(db, customer, Ct);
            Assert.Equal(bulk.GetValueOrDefault(customer, CustomerDebt.None), single);
            Assert.True(single.Total >= 0, where);

            foreach (var order in active)
            {
                var paid = order.Payments + order.Refunds;
                Assert.True(paid >= 0 && paid <= order.Total, $"{where}: order {order.Id} total {order.Total} paid {paid}");
                var settled = paid > 0 && paid >= order.Total;
                Assert.True(settled == (order.PaidStatus == PaidStatus.Paid), $"{where}: order {order.Id} total {order.Total} paid {paid} status {order.PaidStatus}");
            }

            var unpaid = await CustomerPayments.UnpaidOrdersAsync(db, customer, Ct);
            Assert.All(unpaid, order => Assert.True(order.Remaining > 0, $"{where}: order {order.OrderId} remaining {order.Remaining}"));

            // The card adds up: what is left on the unpaid orders is exactly the ledger debt.
            Assert.True(unpaid.Sum(order => order.Remaining) == -ledger, $"{where}: customer {customer} unpaid {unpaid.Sum(order => order.Remaining)} vs ledger {ledger}");
        }
    }

    /// <summary>
    /// The report over a month window (every menu of the run inside it; the money's window ends today): sales are the
    /// not-cancelled orders, dishes add up to their subtotals and addresses to their totals, the money is the ledger's
    /// payments and refunds, and sales − money = what is owed: −Σ ledger plus the orders not charged yet.
    /// </summary>
    private async Task ReportCheckAsync(OrderSeed seed, DateOnly lastMenuDay, string where)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        await db.Database.ExecuteSqlRawAsync(CookDailyStatsView.RefreshSql, Ct);
        var reports = new CookReports(db);
        var window = ReportPeriods.Window(ReportGranularity.Month, lastMenuDay);
        var buckets = await reports.BucketsAsync(window, Ct);
        var all = new ReportRange(window[0].Start, window[^1].End);

        var live = await db.Orders.Where(order => order.Status != OrderStatus.Cancelled)
            .Select(order => new { order.Subtotal, order.Total, Charged = db.LedgerEntries.Any(entry => entry.OrderId == order.Id && entry.Type == LedgerEntryType.OrderCharge) })
            .ToListAsync(Ct);
        var money = await db.LedgerEntries.Where(entry => entry.Type == LedgerEntryType.Payment || entry.Type == LedgerEntryType.Refund)
            .SumAsync(entry => (long?)entry.Amount, Ct) ?? 0;
        var ledger = await db.LedgerEntries.SumAsync(entry => (long?)entry.Amount, Ct) ?? 0;
        var sales = buckets.Sum(bucket => bucket.Sales);
        // Ledger entries carry the database clock (the real date the test runs), menus the run's own dates.
        var written = await reports.BucketsAsync(ReportPeriods.Window(ReportGranularity.Month, Domain.TashkentTime.Today(DateTimeOffset.UtcNow)), Ct);
        var net = written.Sum(bucket => bucket.Net);

        Assert.True(sales == live.Sum(order => order.Total), $"{where}: report sales {sales} vs orders {live.Sum(order => order.Total)}");
        Assert.Equal(live.Count, buckets.Sum(bucket => bucket.Orders));
        Assert.True(net == money, $"{where}: report net {net} vs ledger money {money}");
        Assert.True(sales - net == -ledger + live.Where(order => !order.Charged).Sum(order => order.Total),
            $"{where}: sales {sales} − net {net} vs ledger {ledger} + uncharged {live.Where(order => !order.Charged).Sum(order => order.Total)}");
        Assert.Equal(live.Sum(order => order.Subtotal), (await reports.DishesAsync(all, null, Ct)).Sum(dish => dish.Total));
        Assert.Equal(sales, (await reports.AddressesAsync(all, Ct)).Sum(row => row.Total));
        Assert.Equal((await CustomerDebt.ComputeManyAsync(db, Ct)).Values.Sum(debt => debt.Total), (await reports.UnpaidAsync(Ct)).Total);
    }
}
