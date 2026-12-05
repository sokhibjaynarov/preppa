using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Reports;
using Oshpazim.Infrastructure.Tests.Orders;

namespace Oshpazim.Infrastructure.Tests.Reports;

/// <summary>
/// Step 12, plan Task 4: the selected period's dishes and addresses (orders on its menu dates, cancelled left out) and
/// what customers owe now (the customer list's <see cref="CustomerDebt"/>, summed).
/// </summary>
public sealed class CookReportsBreakdownTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateOnly Monday = new(2026, 11, 30);

    [Fact]
    public async Task Dishes_OfTheSelectedPeriodOnly_ByQuantity_AndAddUpToTheSubtotals()
    {
        var clock = new TestClock(OrderSeed.Now);
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 3);
        var tuesday = await DebtSeed.AddMenuAsync(fixture, seed, Monday.AddDays(1), Ct);
        var monday = await ReportSeed.MenuAsync(fixture, seed, clock, Monday, Ct);
        await ReportSeed.OrderAsync(fixture, seed, clock, monday.MenuId, seed.Customers[0], Ct, plov: 2, salad: 1, itemPlov: monday.PlovItemId, itemSalad: monday.SaladItemId);
        await ReportSeed.OrderAsync(fixture, seed, clock, monday.MenuId, seed.Customers[1], Ct, plov: 1, itemPlov: monday.PlovItemId);
        var cancelled = await ReportSeed.OrderAsync(fixture, seed, clock, monday.MenuId, seed.Customers[2], Ct, plov: 5, itemPlov: monday.PlovItemId);
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            Assert.Null((await new OrderService(db, clock).CancelAsync(cancelled.Id, Ct)).Error);
        }

        await ReportSeed.OrderAsync(fixture, seed, clock, tuesday.MenuId, seed.Customers[0], Ct, plov: 0, salad: 4, itemSalad: tuesday.SaladItemId);

        var report = await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Day, Monday.AddDays(1), Ct, anchor: Monday);

        Assert.Equal(Monday, report.Selected.Start);
        Assert.Equal(
            [("Plov", 3L, 90_000L), ("Salat", 1L, 12_000L)],
            report.Dishes.Select(dish => (dish.Name, dish.Qty, dish.Total)).ToArray());

        var week = await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Week, Monday.AddDays(1), Ct);
        Assert.Equal(
            [("Salat", 5L, 60_000L), ("Plov", 3L, 90_000L)],
            week.Dishes.Select(dish => (dish.Name, dish.Qty, dish.Total)).ToArray());

        await using var check = fixture.CreateContext(seed.CookId);
        var subtotals = check.Orders.Where(order => order.Status != OrderStatus.Cancelled).Sum(order => order.Subtotal);
        Assert.Equal(subtotals, week.Dishes.Sum(dish => dish.Total));
    }

    [Fact]
    public async Task Dishes_TieBreakOnTotal_AndTheListIsCut()
    {
        var clock = new TestClock(OrderSeed.Now);
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 1);
        var menu = await ReportSeed.MenuAsync(fixture, seed, clock, Monday, Ct);
        await ReportSeed.OrderAsync(fixture, seed, clock, menu.MenuId, seed.Customers[0], Ct, plov: 2, salad: 2, itemPlov: menu.PlovItemId, itemSalad: menu.SaladItemId);
        await using var db = fixture.CreateContext(seed.CookId);

        var all = await new CookReports(db).DishesAsync(new ReportRange(Monday, Monday), limit: null, Ct);
        var top = await new CookReports(db).DishesAsync(new ReportRange(Monday, Monday), limit: 1, Ct);

        Assert.Equal(["Plov", "Salat"], all.Select(dish => dish.Name).ToArray());
        Assert.Equal(["Plov"], top.Select(dish => dish.Name).ToArray());
        Assert.Equal(10, CookReports.TopDishes);
    }

    [Fact]
    public async Task Addresses_SharedByOrders_PersonalInOneUnnamedRowLast_AndAddUpToSales()
    {
        var clock = new TestClock(OrderSeed.Now);
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 6);
        var bank = await OrderSeed.AddSharedAddressAsync(fixture, seed.CookId, Ct, name: "Bank", fee: 7_000);
        var home3 = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[3], Ct, name: "Uyim");
        var home4 = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[4], Ct, name: "Ishxona");
        var menu = await ReportSeed.MenuAsync(fixture, seed, clock, Monday, Ct);
        var orders = new List<Order>
        {
            await ReportSeed.OrderAsync(fixture, seed, clock, menu.MenuId, seed.Customers[0], Ct, plov: 1, itemPlov: menu.PlovItemId),
            await ReportSeed.OrderAsync(fixture, seed, clock, menu.MenuId, seed.Customers[1], Ct, plov: 1, itemPlov: menu.PlovItemId),
            await ReportSeed.OrderAsync(fixture, seed, clock, menu.MenuId, seed.Customers[2], Ct, plov: 3, itemPlov: menu.PlovItemId, addressId: bank),
            await ReportSeed.OrderAsync(fixture, seed, clock, menu.MenuId, seed.Customers[3], Ct, plov: 1, itemPlov: menu.PlovItemId, addressId: home3),
            await ReportSeed.OrderAsync(fixture, seed, clock, menu.MenuId, seed.Customers[4], Ct, plov: 2, itemPlov: menu.PlovItemId, addressId: home4),
        };
        var cancelled = await ReportSeed.OrderAsync(fixture, seed, clock, menu.MenuId, seed.Customers[5], Ct, plov: 1, itemPlov: menu.PlovItemId, addressId: bank);
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            Assert.Null((await new OrderService(db, clock).CancelAsync(cancelled.Id, Ct)).Error);
        }

        var report = await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Day, Monday, Ct);

        // IT Park and the personal row both have 2 orders; personal stays last whatever its numbers.
        Assert.Equal(
            [(seed.AddressId, "IT Park", false, 2L), (bank, "Bank", false, 1L), ((long?)null, (string?)null, true, 2L)],
            report.Addresses.Select(row => (row.AddressId, row.Name, row.Personal, row.Orders)).ToArray());
        Assert.Equal(orders[2].Total, report.Addresses[1].Total);
        Assert.Equal(orders[3].Total + orders[4].Total, report.Addresses[2].Total);
        Assert.Equal(report.Selected.Sales, report.Addresses.Sum(row => row.Total));
        Assert.Equal(report.Selected.Orders, report.Addresses.Sum(row => row.Orders));
    }

    [Fact]
    public async Task Addresses_SameOrderCount_SortByTotal()
    {
        var clock = new TestClock(OrderSeed.Now);
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 2);
        var bank = await OrderSeed.AddSharedAddressAsync(fixture, seed.CookId, Ct, name: "Bank", fee: 7_000);
        var menu = await ReportSeed.MenuAsync(fixture, seed, clock, Monday, Ct);
        await ReportSeed.OrderAsync(fixture, seed, clock, menu.MenuId, seed.Customers[0], Ct, plov: 1, itemPlov: menu.PlovItemId);
        await ReportSeed.OrderAsync(fixture, seed, clock, menu.MenuId, seed.Customers[1], Ct, plov: 2, itemPlov: menu.PlovItemId, addressId: bank);

        var report = await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Day, Monday, Ct);

        Assert.Equal(["Bank", "IT Park"], report.Addresses.Select(row => row.Name).ToArray());
    }

    [Fact]
    public async Task Unpaid_IsTheCustomerListsDebt_LedgerPlusOpenCredit_ForThisCookOnly()
    {
        var clock = new TestClock(OrderSeed.Now);
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 3, creditAllowed: true);
        var other = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 1);
        await OrderSeed.AddLedgerEntryAsync(fixture, other.CookId, other.Customers[0], -99_000, Ct);

        // Monday (closed): a cash order of customer 0, part paid; customer 2 paid ahead (a positive balance owes nothing).
        var monday = await ReportSeed.MenuAsync(fixture, seed, clock, Monday, Ct);
        var cash = await ReportSeed.OrderAsync(fixture, seed, clock, monday.MenuId, seed.Customers[0], Ct, plov: 2, itemPlov: monday.PlovItemId);
        clock.Now = monday.DeadlineAt.AddMinutes(1);
        await DebtSeed.CloseDueAsync(fixture, seed, clock, Ct);
        await ReportMoney.PayAsync(fixture, seed, clock, seed.Customers[0], 20_000, clock.Now, Ct);
        await OrderSeed.AddLedgerEntryAsync(fixture, seed.CookId, seed.Customers[2], 10_000, Ct);

        // Tuesday (open): a credit order of customer 1, not in the ledger yet.
        var tuesday = await ReportSeed.MenuAsync(fixture, seed, clock, Monday.AddDays(1), Ct);
        var credit = await ReportSeed.OrderAsync(fixture, seed, clock, tuesday.MenuId, seed.Customers[1], Ct, plov: 1, itemPlov: tuesday.PlovItemId,
            method: OrderPaymentMethod.Credit);

        var report = await ReportSeed.ReportAsync(fixture, seed.CookId, ReportGranularity.Day, Monday.AddDays(1), Ct);

        var ledgerDebt = cash.Total - 20_000;
        Assert.Equal(new ReportUnpaid(ledgerDebt + credit.Total, ledgerDebt, credit.Total, 2), report.Unpaid);
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal((await CustomerDebt.ComputeManyAsync(db, Ct)).Values.Sum(debt => debt.Total), report.Unpaid.Total);
    }
}
