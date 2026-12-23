using Microsoft.EntityFrameworkCore;
using Preppa.Domain;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Infrastructure.Users;

public enum ForgetBlockerKind
{
    /// <summary>An order still to be cooked, delivered or picked up; <see cref="ForgetBlocker.Date"/> is its menu's.</summary>
    Order,

    /// <summary>Not paid, and nothing the cook has yet to look at pays it; with <see cref="ForgetBlocker.Amount"/>.</summary>
    Unpaid,

    /// <summary>Cash a courier took and the cook has not confirmed; with <see cref="ForgetBlocker.Amount"/>.</summary>
    CourierCash,

    /// <summary>A card receipt the cook has not looked at; <see cref="ForgetBlocker.Date"/> is its order's menu's.</summary>
    Receipt,
}

/// <param name="Cook">The cook's name.</param>
public sealed record ForgetBlocker(string Cook, ForgetBlockerKind Kind, long? Amount = null, DateOnly? Date = null);

/// <summary>
/// What is still open between a customer and a cook, so that erasing the customer would leave the cook with an order or money
/// that is nobody's (SPEC "Boshqa qoidalar"). Platform code: no tenant.
/// </summary>
internal static class ForgetBlockers
{
    /// <returns>By cook, and at one cook the orders first.</returns>
    public static async Task<IReadOnlyList<ForgetBlocker>> FindAsync(
        PreppaDbContext db, IReadOnlyCollection<long> cookCustomerIds, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // An order of today or later until it is delivered: an older one nobody marked says nothing about its food. On a menu
        // that is still open it counts whatever its date, because its amount reaches the ledger only with the close.
        var today = TashkentTime.Today(now);
        var menus = db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]);
        var orders = await db.Orders.IgnoreQueryFilters([TenantFilter.Name])
            .Where(order => cookCustomerIds.Contains(order.CookCustomerId) && order.Status != OrderStatus.Cancelled)
            .Join(menus, order => order.MenuId, menu => menu.Id, (order, menu) => new { order.CookCustomerId, order.Status, menu.Date, MenuStatus = menu.Status })
            .Where(row => row.MenuStatus == MenuStatus.Open
                || (row.MenuStatus != MenuStatus.Cancelled && row.Status != OrderStatus.Delivered && row.Date >= today))
            .OrderBy(row => row.Date)
            .Select(row => new { row.CookCustomerId, row.Date })
            .ToListAsync(cancellationToken);

        var receipts = await db.PaymentReceipts.IgnoreQueryFilters([TenantFilter.Name])
            .Where(receipt => cookCustomerIds.Contains(receipt.CookCustomerId) && receipt.Status == ReceiptStatus.Pending)
            .Join(db.Orders.IgnoreQueryFilters([TenantFilter.Name]), receipt => receipt.OrderId, order => order.Id, (_, order) => order)
            .Join(menus, order => order.MenuId, menu => menu.Id, (order, menu) => new { order.Id, order.CookCustomerId, menu.Date })
            .OrderBy(row => row.Date)
            .ToListAsync(cancellationToken);
        var cash = await db.Payments.IgnoreQueryFilters([TenantFilter.Name])
            .Where(payment => cookCustomerIds.Contains(payment.CookCustomerId) && payment.Status == PaymentStatus.Pending)
            .GroupBy(payment => payment.CookCustomerId)
            .Select(group => new { CookCustomerId = group.Key, Sum = group.Sum(payment => payment.Amount) })
            .ToDictionaryAsync(row => row.CookCustomerId, row => row.Sum, cancellationToken);

        // Money that is on its way is not asked for twice: neither the courier's cash nor what a waiting receipt pays.
        var underReview = receipts.Select(receipt => receipt.Id).ToList();
        var ledger = await db.LedgerEntries.IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => cookCustomerIds.Contains(entry.CookCustomerId))
            .GroupBy(entry => entry.CookCustomerId)
            .Select(group => new
            {
                CookCustomerId = group.Key,
                Sum = group.Sum(entry => entry.Amount),
                UnderReview = group.Sum(entry => entry.OrderId != null && underReview.Contains(entry.OrderId.Value) ? entry.Amount : 0),
            })
            .ToDictionaryAsync(row => row.CookCustomerId, cancellationToken);

        var cooks = await db.CookCustomers.IgnoreQueryFilters([TenantFilter.Name])
            .Where(profile => cookCustomerIds.Contains(profile.Id))
            .Join(db.Cooks.IgnoreQueryFilters([TenantFilter.Name]), profile => profile.CookId, cook => cook.Id, (profile, cook) => new { profile.Id, cook.DisplayName })
            .OrderBy(row => row.DisplayName).ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);
        var found = new List<ForgetBlocker>();
        foreach (var cook in cooks)
        {
            found.AddRange(orders.Where(row => row.CookCustomerId == cook.Id)
                .Select(row => new ForgetBlocker(cook.DisplayName, ForgetBlockerKind.Order, Date: row.Date)));

            var taken = cash.GetValueOrDefault(cook.Id);
            var unpaid = ledger.TryGetValue(cook.Id, out var sums)
                ? new CustomerDebt(sums.Sum).Total - new CustomerDebt(sums.UnderReview).Total - taken
                : 0;
            if (unpaid > 0)
            {
                found.Add(new ForgetBlocker(cook.DisplayName, ForgetBlockerKind.Unpaid, unpaid));
            }

            if (taken > 0)
            {
                found.Add(new ForgetBlocker(cook.DisplayName, ForgetBlockerKind.CourierCash, taken));
            }

            found.AddRange(receipts.Where(row => row.CookCustomerId == cook.Id)
                .Select(row => new ForgetBlocker(cook.DisplayName, ForgetBlockerKind.Receipt, Date: row.Date)));
        }

        return found;
    }
}
