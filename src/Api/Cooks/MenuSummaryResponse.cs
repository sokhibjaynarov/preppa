using Oshpazim.Api.Deadlines;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;

namespace Oshpazim.Api.Cooks;

public sealed record SummaryKitchenLine(long MenuItemId, string Name, int Qty);

public sealed record SummaryPackingOrder(
    long OrderId, string CustomerName, List<SummaryKitchenLine> Items, string? Comment, List<string> Gifts, long Total,
    OrderPaymentMethod PaymentMethod, PaidStatus PaidStatus, bool Late);

/// <param name="Cash">Unpaid cash orders' total: what the courier collects here.</param>
public sealed record SummaryAddressResponse(
    long AddressId, string Name, string? AddressText, string? FloorNote, string? ContactName, string? ContactPhone,
    int Orders, long Total, long Cash, List<SummaryPackingOrder> Packing);

/// <param name="Final">The menu has closed: bonuses are applied and the lists are final.</param>
public sealed record MenuSummaryResponse(
    long MenuId, DateOnly Date, MenuStatus Status, bool Final, int Orders, long Total,
    List<SummaryKitchenLine> Kitchen, List<SummaryAddressResponse> Addresses)
{
    /// <summary>
    /// The Mini App's "Xulosa" screen: the same data as the bot summary. An order placed after the close
    /// (<see cref="SummaryPackingOrder.Late"/>) is marked.
    /// </summary>
    public static MenuSummaryResponse From(SummaryData data) => new(
        data.Menu.Id,
        data.Menu.Date,
        data.Menu.Status,
        data.Final,
        data.Orders.Count,
        data.Total,
        data.Kitchen.Select(line => new SummaryKitchenLine(line.MenuItemId, line.Name, line.Qty)).ToList(),
        data.AddressesInOrder.Select(address =>
        {
            var orders = data.Orders.Where(order => order.AddressId == address.Id)
                .OrderBy(order => order.CustomerName, StringComparer.Ordinal).ToList();
            return new SummaryAddressResponse(
                address.Id, address.Name, address.AddressText, address.FloorNote, address.ContactName, address.ContactPhone,
                orders.Count, orders.Sum(order => order.Total), data.CashFor(address.Id),
                orders.Select(order => new SummaryPackingOrder(
                    order.Id,
                    order.CustomerName,
                    order.Lines.Select(line => new SummaryKitchenLine(line.MenuItemId, line.Name, line.Qty)).ToList(),
                    order.Comment,
                    [.. order.Gifts],
                    order.Total,
                    order.PaymentMethod,
                    order.PaidStatus,
                    Late: data.Menu.ClosedAt is { } closedAt && order.CreatedAt > closedAt)).ToList());
        }).ToList());
}
