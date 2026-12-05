using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Tests.Orders;

namespace Oshpazim.Infrastructure.Tests.Reports;

/// <summary>
/// Step 12, plan Task 3: "Tushum" = payments − refunds, on the Tashkent day the ledger entry was written. Charges and
/// adjustments are debt, not money. A refund is taken off the money once; sales already drop by the cancelled order.
/// </summary>
public sealed class CookReportsRevenueTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateOnly Monday = new(2026, 11, 30);

    /// <summary>Tashkent wall-clock on a date, as an instant.</summary>
    private static DateTimeOffset Tashkent(DateOnly date, int hour, int minute = 0, int second = 0) =>
        new(date.ToDateTime(new TimeOnly(hour, minute, second)), TimeSpan.FromHours(5));

    /// <summary>A cook with one closed Monday menu: one cash order per customer (plov × <paramref name="plov"/>).</summary>
    private async Task<(OrderSeed Seed, TestClock Clock, List<Order> Orders, (long MenuId, long SaladItemId, long PlovItemId, DateTimeOffset DeadlineAt) Menu)> ClosedMondayAsync(
        int customers = 1, int plov = 2)
    {
        var clock = new TestClock(OrderSeed.Now);
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: customers);
        var menu = await ReportSeed.MenuAsync(fixture, seed, clock, Monday, Ct);
        var orders = new List<Order>();
        foreach (var customer in seed.Customers)
        {
            orders.Add(await ReportSeed.OrderAsync(fixture, seed, clock, menu.MenuId, customer, Ct, plov: plov, itemPlov: menu.PlovItemId));
        }

        clock.Now = menu.DeadlineAt.AddMinutes(1);
        await ReportMoney.AtAsync(fixture, seed.CookId, Tashkent(Monday, 11), () => DebtSeed.CloseDueAsync(fixture, seed, clock, Ct), Ct);
        return (seed, clock, orders, menu);
    }

    [Fact]
    public async Task OnlyPaymentsAndRefundsCount_NotChargesOrAdjustments()
    {
        var (seed, clock, orders, _) = await ClosedMondayAsync();
        await ReportMoney.PayAsync(fixture, seed, clock, seed.Customers[0], 25_000, Tashkent(Monday, 15), Ct);
        await ReportMoney.AtAsync(fixture, seed.CookId, Tashkent(Monday, 16),
            () => OrderSeed.AddLedgerEntryAsync(fixture, seed.CookId, seed.Customers[0], -3_000, Ct), Ct);

        var report = await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Day, Monday, Ct);

        var day = report.Buckets[^1];
        Assert.Equal((25_000L, 0L, 25_000L), (day.Received, day.Refunded, day.Net));
        Assert.Equal(orders[0].Total, day.Sales);
    }

    [Fact]
    public async Task MoneyFallsOnTheTashkentDay_AtMidnightAndAcrossWeeksAndMonths()
    {
        var (seed, clock, _, _) = await ClosedMondayAsync(plov: 3);
        var sunday = Monday.AddDays(-1);

        await ReportMoney.PayAsync(fixture, seed, clock, seed.Customers[0], 1_000, Tashkent(sunday, 23, 59, 59), Ct); // last week, November
        await ReportMoney.PayAsync(fixture, seed, clock, seed.Customers[0], 2_000, Tashkent(Monday, 0), Ct);          // 19:00 UTC Sunday
        await ReportMoney.PayAsync(fixture, seed, clock, seed.Customers[0], 4_000, Tashkent(Monday, 23, 59, 59), Ct);
        await ReportMoney.PayAsync(fixture, seed, clock, seed.Customers[0], 8_000, Tashkent(Monday.AddDays(1), 0), Ct); // 1 December

        var days = await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Day, Monday.AddDays(1), Ct);
        Assert.Equal(1_000, days.Buckets[^3].Received);
        Assert.Equal(6_000, days.Buckets[^2].Received);
        Assert.Equal(8_000, days.Buckets[^1].Received);

        var weeks = await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Week, Monday.AddDays(1), Ct);
        Assert.Equal(1_000, weeks.Buckets[^2].Received);
        Assert.Equal(14_000, weeks.Buckets[^1].Received);

        var months = await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Month, Monday.AddDays(1), Ct);
        Assert.Equal(7_000, months.Buckets[^2].Received);
        Assert.Equal(8_000, months.Buckets[^1].Received);
    }

    [Fact]
    public async Task CancelledPaidOrder_LeavesSales_AndItsRefundIsTakenOffTheMoneyOnce()
    {
        var (seed, clock, orders, _) = await ClosedMondayAsync();
        var total = orders[0].Total;
        await ReportMoney.PayAsync(fixture, seed, clock, seed.Customers[0], total, Tashkent(Monday, 15), Ct);
        await ReportMoney.AtAsync(fixture, seed.CookId, Tashkent(Monday.AddDays(1), 10), async () =>
        {
            await using var db = fixture.CreateContext(seed.CookId);
            Assert.Null((await new OrderService(db, clock).CancelAsync(orders[0].Id, Ct, allowClosedMenu: true, actorUserId: seed.OwnerUserId)).Error);
        }, Ct);

        var days = await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Day, Monday.AddDays(1), Ct);
        var monday = days.Buckets[^2];
        var tuesday = days.Buckets[^1];
        Assert.Equal((0L, 0L), (monday.Orders, monday.Sales)); // the cancelled order is out of sales, not below zero
        Assert.Equal((total, 0L, total), (monday.Received, monday.Refunded, monday.Net));
        Assert.Equal((0L, total, -total), (tuesday.Received, tuesday.Refunded, tuesday.Net)); // a refund day is negative

        var week = (await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Week, Monday.AddDays(1), Ct)).Buckets[^1];
        Assert.Equal((0L, 0L), (week.Sales, week.Net));
    }

    [Fact]
    public async Task EditOfAPaidOrder_SmallerRefundsTheDifference_BiggerLeavesTheMoneyAlone()
    {
        var (seed, clock, orders, menu) = await ClosedMondayAsync(customers: 2);
        foreach (var (order, customer) in orders.Zip(seed.Customers))
        {
            await ReportMoney.PayAsync(fixture, seed, clock, customer, order.Total, Tashkent(Monday, 15), Ct);
        }

        // Plov 2 → 1 for the first customer (paid over the new total: a refund), plov 2 → 3 for the second (owed again).
        long smaller = 0, bigger = 0;
        await ReportMoney.AtAsync(fixture, seed.CookId, Tashkent(Monday, 18), async () =>
        {
            await using var db = fixture.CreateContext(seed.CookId);
            var service = new OrderService(db, clock);
            var down = await service.ChangeAsync(orders[0].Id, new ChangeOrderRequest(seed.AddressId, [new OrderLine(menu.PlovItemId, 1)], OrderPaymentMethod.Cash, null), Ct,
                allowClosedMenu: true, actorUserId: seed.OwnerUserId);
            Assert.Null(down.Error);
            smaller = down.Order!.Total;
            var up = await service.ChangeAsync(orders[1].Id, new ChangeOrderRequest(seed.AddressId, [new OrderLine(menu.PlovItemId, 3)], OrderPaymentMethod.Cash, null), Ct,
                allowClosedMenu: true, actorUserId: seed.OwnerUserId);
            Assert.Null(up.Error);
            bigger = up.Order!.Total;
        }, Ct);

        var day = (await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Day, Monday, Ct)).Buckets[^1];
        Assert.Equal(smaller + bigger, day.Sales);
        Assert.Equal(orders[0].Total + orders[1].Total, day.Received);
        Assert.Equal(orders[0].Total - smaller, day.Refunded);
        Assert.Equal(smaller + orders[1].Total, day.Net);
    }

    [Fact]
    public async Task AnotherCooksMoney_NeverCounts()
    {
        var mine = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 1);
        var (other, clock, orders, _) = await ClosedMondayAsync();
        await ReportMoney.PayAsync(fixture, other, clock, other.Customers[0], orders[0].Total, Tashkent(Monday, 15), Ct);

        var report = await ReportSeed.ReportAsync(fixture, mine.CookId, ReportGranularity.Day, Monday, Ct);

        Assert.All(report.Buckets, bucket => Assert.Equal((0L, 0L), (bucket.Received, bucket.Refunded)));
    }
}
