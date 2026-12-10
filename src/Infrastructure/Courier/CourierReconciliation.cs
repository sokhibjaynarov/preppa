using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Infrastructure.Courier;

/// <param name="Expected">"Olinishi kerak": what is still owed on the link's live cash orders, plus what the link's courier already handed over (confirmed). An order's owed amount counts on one link only: the one holding its pending cash, else the newest link covering its address.</param>
/// <param name="Marked">"Kuryer belgilagan": pending + confirmed through this link.</param>
/// <param name="CookMarked">Paid on those cash orders without the courier (the cook's own "To'landi" or payments).</param>
public sealed record CourierLinkTotals(long LinkId, long Expected, long Marked, long Pending, long Confirmed, long CookMarked)
{
    public long Difference => Expected - Marked;
}

/// <summary>
/// The end-of-day reconciliation (SPEC "Kuryer" 7, step 13 decision 13), per courier link of a menu. Only cash orders:
/// card orders are not collected by the courier. Read from the ledger and <c>payments</c>; nothing stored.
/// </summary>
public sealed class CourierReconciliation(OshpazimDbContext db)
{
    public async Task<Dictionary<long, CourierLinkTotals>> ForMenuAsync(long menuId, CancellationToken cancellationToken)
    {
        var links = await db.CourierLinks.AsNoTracking().Where(link => link.MenuId == menuId)
            .Select(link => new { link.Id, link.AddressIds }).ToListAsync(cancellationToken);
        var ledger = db.LedgerEntries;
        var orders = await db.Orders.AsNoTracking()
            // Pickup and taxi orders never ride with a courier (19-qadam).
            .Where(order => order.MenuId == menuId && order.Status != OrderStatus.Cancelled && order.PaymentMethod == OrderPaymentMethod.Cash
                && order.Fulfillment == OrderFulfillment.Delivery && order.AddressId != null)
            .Select(order => new
            {
                order.Id,
                AddressId = order.AddressId!.Value,
                order.Total,
                Paid = ledger.Where(entry => entry.OrderId == order.Id
                        && (entry.Type == LedgerEntryType.Payment || entry.Type == LedgerEntryType.Refund))
                    .Sum(entry => (long?)entry.Amount) ?? 0,
            })
            .ToListAsync(cancellationToken);
        var orderIds = orders.Select(order => order.Id).ToList();
        var payments = await db.Payments.AsNoTracking()
            .Where(payment => payment.OrderId != null && orderIds.Contains(payment.OrderId.Value) && payment.CourierLinkId != null)
            .Select(payment => new { payment.CourierLinkId, payment.OrderId, payment.Amount, payment.Status })
            .ToListAsync(cancellationToken);
        var courierConfirmed = payments.Where(payment => payment.Status == PaymentStatus.Confirmed)
            .GroupBy(payment => payment.OrderId!.Value).ToDictionary(group => group.Key, group => group.Sum(payment => payment.Amount));

        // What is still owed on an order belongs to one link: the one its waiting cash entry is on, else the newest link
        // covering its address (a revoked link and its replacement do not both expect it).
        var pendingLink = payments.Where(payment => payment.Status == PaymentStatus.Pending)
            .ToDictionary(payment => payment.OrderId!.Value, payment => payment.CourierLinkId!.Value);
        var owner = orders.ToDictionary(order => order.Id, order => pendingLink.TryGetValue(order.Id, out var linkId)
            ? linkId
            : links.Where(link => link.AddressIds is null || link.AddressIds.Contains(order.AddressId)).Select(link => (long?)link.Id).Max());

        var result = new Dictionary<long, CourierLinkTotals>();
        foreach (var link in links)
        {
            var mine = orders.Where(order => owner[order.Id] == link.Id).ToList();
            var linkPayments = payments.Where(payment => payment.CourierLinkId == link.Id).ToList();
            var pending = linkPayments.Where(payment => payment.Status == PaymentStatus.Pending).Sum(payment => payment.Amount);
            var confirmed = linkPayments.Where(payment => payment.Status == PaymentStatus.Confirmed).Sum(payment => payment.Amount);
            var remaining = mine.Sum(order => Math.Max(0, order.Total - order.Paid));
            var cookMarked = mine.Sum(order => Math.Max(0, order.Paid - courierConfirmed.GetValueOrDefault(order.Id)));
            result[link.Id] = new CourierLinkTotals(link.Id, remaining + confirmed, pending + confirmed, pending, confirmed, cookMarked);
        }

        return result;
    }
}
