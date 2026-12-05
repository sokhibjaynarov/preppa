using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Persistence.Views;
using Oshpazim.Infrastructure.Reports;
using Oshpazim.Infrastructure.Tests.Orders;

namespace Oshpazim.Infrastructure.Tests.Reports;

/// <summary>Step 12 helpers: orders on dated menus through the real order service, and the report read as the cook.</summary>
internal static class ReportSeed
{
    /// <summary>An open menu on <paramref name="date"/> and the clock an hour before its deadline.</summary>
    public static async Task<(long MenuId, long SaladItemId, long PlovItemId, DateTimeOffset DeadlineAt)> MenuAsync(
        PostgresFixture fixture, OrderSeed seed, TestClock clock, DateOnly date, CancellationToken cancellationToken)
    {
        var menu = await DebtSeed.AddMenuAsync(fixture, seed, date, cancellationToken);
        clock.Now = menu.DeadlineAt.AddHours(-1);
        return menu;
    }

    public static Task<Order> OrderAsync(
        PostgresFixture fixture, OrderSeed seed, TestClock clock, long menuId, long customer, CancellationToken cancellationToken,
        int plov = 1, int salad = 0, long? itemPlov = null, long? itemSalad = null, OrderPaymentMethod method = OrderPaymentMethod.Cash,
        long? addressId = null)
    {
        List<OrderLine> lines = [];
        if (plov > 0)
        {
            lines.Add(new OrderLine(itemPlov!.Value, plov));
        }

        if (salad > 0)
        {
            lines.Add(new OrderLine(itemSalad!.Value, salad));
        }

        return DebtSeed.PlaceAsync(fixture, seed, clock, menuId, customer, lines, method, cancellationToken, addressId);
    }

    /// <summary>Refreshes the stats view, then builds the report as the cook (through the tenant filter).</summary>
    public static async Task<CookReport> ReportAsync(
        PostgresFixture fixture, long cookId, ReportGranularity granularity, DateOnly today, CancellationToken cancellationToken, DateOnly? anchor = null)
    {
        await using var db = fixture.CreateContext(cookId);
        await db.Database.ExecuteSqlRawAsync(CookDailyStatsView.RefreshSql, cancellationToken);
        var selected = ReportPeriods.BucketOf(granularity, anchor ?? today);
        return await new CookReports(db).BuildAsync(granularity, today, selected, cancellationToken);
    }

    /// <summary>Totals of the cook's not-cancelled orders on menus of <paramref name="from"/> … <paramref name="to"/>.</summary>
    public static async Task<(long Orders, long Sales)> OrdersAsync(PostgresFixture fixture, long cookId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        await using var db = fixture.CreateContext(cookId);
        var totals = await db.Orders
            .Where(order => order.Status != OrderStatus.Cancelled
                && db.DailyMenus.Any(menu => menu.Id == order.MenuId && menu.Date >= from && menu.Date <= to))
            .Select(order => order.Total)
            .ToListAsync(cancellationToken);
        return (totals.Count, totals.Sum());
    }
}
