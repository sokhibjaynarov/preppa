using Oshpazim.Api.Addresses;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Deadlines;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;

namespace Oshpazim.Api.Cooks;

public sealed record SummaryKitchenLine(long MenuItemId, string Name, int Qty);

public sealed record SummaryPackingOrder(
    long OrderId, string CustomerName, List<SummaryKitchenLine> Items, string? Comment, List<string> Gifts, long Total,
    OrderPaymentMethod PaymentMethod, PaidStatus PaidStatus, bool Late);

/// <summary>One stop of the delivery list (<see cref="SummaryAddress"/>): from the orders' address copies.</summary>
/// <param name="Name">Null when <paramref name="Hidden"/>.</param>
/// <param name="Lat">Null for a text-only address: listed, not on the map.</param>
/// <param name="ContactName">The contact person (shared) or the customer (personal).</param>
/// <param name="ContactPhone">Masked for a support admin acting as the cook (<see cref="CookViewer.Phone"/>).</param>
/// <param name="Cash">Unpaid cash orders' total: what the courier collects here.</param>
/// <param name="Hidden">
/// A personal address and an admin acting as the cook (step 14 plan decision 4): no place field, the point neither; the
/// customer's name stays.
/// </param>
public sealed record SummaryAddressResponse(
    long AddressId, AddressKind Kind, string? Name, double? Lat, double? Lng, string? AddressText, string? Entrance, string? Floor,
    string? Apartment, string? Landmark, string? Note, string? ContactName, string? ContactPhone,
    int Orders, long Total, long Cash, List<SummaryPackingOrder> Packing, bool Hidden);

/// <param name="Final">The menu has closed: bonuses are applied and the lists are final.</param>
public sealed record MenuSummaryResponse(
    long MenuId, DateOnly Date, MenuStatus Status, bool Final, int Orders, long Total,
    List<SummaryKitchenLine> Kitchen, List<SummaryAddressResponse> Addresses)
{
    /// <summary>
    /// The Mini App's "Xulosa" screen: the same data as the bot summary, as <paramref name="viewer"/> may see it
    /// (<see cref="CookAddressView"/>). An order placed after the close (<see cref="SummaryPackingOrder.Late"/>) is marked.
    /// </summary>
    public static MenuSummaryResponse From(SummaryData data, CookViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(viewer);
        return new(
            data.Menu.Id,
            data.Menu.Date,
            data.Menu.Status,
            data.Final,
            data.Orders.Count,
            data.Total,
            data.Kitchen.Select(line => new SummaryKitchenLine(line.MenuItemId, line.Name, line.Qty)).ToList(),
            data.AddressesInOrder.Select(address =>
            {
                var place = CookAddressView.Of(address, viewer);
                var orders = data.Orders.Where(order => order.AddressId == address.Id)
                    .OrderBy(order => order.CustomerName, StringComparer.Ordinal).ToList();
                return new SummaryAddressResponse(
                    address.Id, place.Kind, place.Name, place.Lat, place.Lng, place.AddressText, place.Entrance, place.Floor,
                    place.Apartment, place.Landmark, place.Note, address.ContactName, viewer.Phone(address.ContactPhone),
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
                        Late: data.Menu.ClosedAt is { } closedAt && order.CreatedAt > closedAt)).ToList(),
                    place.Hidden);
            }).ToList());
    }
}
