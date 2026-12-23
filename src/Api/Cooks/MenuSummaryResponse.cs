using Preppa.Api.Addresses;
using Preppa.Api.Auth;
using Preppa.Api.Deadlines;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;

namespace Preppa.Api.Cooks;

/// <summary>A dish to cook, by dish (step 17): sets and alone added up, with the sources.</summary>
public sealed record SummaryKitchenLine(long DishId, string Name, int Qty, List<SummaryKitchenSource> Sources);

/// <param name="SetName">Null: the dish ordered alone.</param>
public sealed record SummaryKitchenSource(string? SetName, int Qty);

public sealed record SummarySetLine(long MenuItemId, string Name, int Qty);

public sealed record SummaryComponentResponse(long DishId, string Name, int Qty);

/// <summary>An order line on the packing list; a set carries its composition (each dish's count in one set).</summary>
public sealed record SummaryPackingLine(long MenuItemId, string Name, int Qty, bool IsSet, List<SummaryComponentResponse> Components);

/// <param name="Fulfillment">Taxi marks the order (the cook sends a taxi); pickup orders are listed apart.</param>
/// <param name="Bonuses">Cook bonuses (2026-12-16): this order's bonuses to pack, from its copy.</param>
public sealed record SummaryPackingOrder(
    long OrderId, string CustomerName, List<SummaryPackingLine> Items, string? Comment, long Total,
    OrderPaymentMethod PaymentMethod, PaidStatus PaidStatus, bool Late, OrderFulfillment Fulfillment = OrderFulfillment.Delivery,
    List<SummaryBonusLine>? Bonuses = null);

/// <summary>A bonus to pack and how many.</summary>
public sealed record SummaryBonusLine(string Name, int Qty);

/// <summary>One stop of the delivery list (<see cref="SummaryAddress"/>): from the orders' address copies.</summary>
/// <param name="Name">Null when <paramref name="Hidden"/>.</param>
/// <param name="Lat">Null for a text-only address: listed, not on the map.</param>
/// <param name="ContactName">The contact person (shared) or the customer (personal).</param>
/// <param name="ContactPhone">Masked for a support admin acting as the cook (<see cref="CookViewer.Phone"/>).</param>
/// <param name="Cash">What is still to be collected here: cash orders less what was paid on them.</param>
/// <param name="Hidden">
/// A personal address and an admin acting as the cook (step 14 plan decision 4): no place field, the point neither; the
/// customer's name stays.
/// </param>
public sealed record SummaryAddressResponse(
    long AddressId, AddressKind Kind, string? Name, double? Lat, double? Lng, string? AddressText, string? Entrance, string? Floor,
    string? Apartment, string? Landmark, string? Note, string? ContactName, string? ContactPhone,
    int Orders, long Total, long Cash, List<SummaryPackingOrder> Packing, bool Hidden);

/// <param name="Final">The menu has closed: the lists are final.</param>
/// <param name="Pickup">19-qadam: the orders customers pick up, by customer (never a delivery stop).</param>
public sealed record MenuSummaryResponse(
    long MenuId, DateOnly Date, MenuStatus Status, bool Final, int Orders, long Total,
    List<SummaryKitchenLine> Kitchen, List<SummaryAddressResponse> Addresses, List<SummarySetLine> Sets, List<SummaryPackingOrder> Pickup,
    List<SummaryBonusLine>? Bonuses = null)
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
            data.Kitchen.Select(line => new SummaryKitchenLine(
                line.DishId, line.Name, line.Qty, line.Sources.Select(source => new SummaryKitchenSource(source.SetName, source.Qty)).ToList())).ToList(),
            data.AddressesInOrder.Select(address =>
            {
                var place = CookAddressView.Of(address, viewer);
                var orders = data.Orders.Where(order => order.AddressId == address.Id)
                    .OrderBy(order => order.CustomerName, StringComparer.Ordinal).ToList();
                return new SummaryAddressResponse(
                    address.Id, place.Kind, place.Name, place.Lat, place.Lng, place.AddressText, place.Entrance, place.Floor,
                    place.Apartment, place.Landmark, place.Note, address.ContactName, viewer.Phone(address.ContactPhone),
                    orders.Count, orders.Sum(order => order.Total), data.CashFor(address.Id),
                    orders.Select(order => Packing(data, order)).ToList(),
                    place.Hidden);
            }).ToList(),
            data.SoldSets.Select(line => new SummarySetLine(line.MenuItemId, line.Name, line.Qty)).ToList(),
            data.PickupOrders.Select(order => Packing(data, order)).ToList(),
            [.. data.Bonuses.Select(bonus => new SummaryBonusLine(bonus.Name, bonus.Qty))]);
    }

    private static SummaryPackingOrder Packing(SummaryData data, SummaryOrder order) => new(
        order.Id,
        order.CustomerName,
        order.Lines.Select(line => new SummaryPackingLine(
            line.MenuItemId, line.Name, line.Qty, line.IsSet,
            line.Components.Select(component => new SummaryComponentResponse(component.DishId, component.Name, component.Qty)).ToList())).ToList(),
        order.Comment,
        order.Total,
        order.PaymentMethod,
        order.PaidStatus,
        Late: data.Menu.ClosedAt is { } closedAt && order.CreatedAt > closedAt,
        order.Fulfillment,
        [.. SummaryData.CountBonuses(order.Lines).Select(bonus => new SummaryBonusLine(bonus.Name, bonus.Qty))]);
}
