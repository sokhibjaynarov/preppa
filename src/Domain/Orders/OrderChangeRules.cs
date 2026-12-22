namespace Preppa.Domain.Orders;

/// <summary>What a change asks of a placed order, next to the order as it is.</summary>
/// <param name="AddressId">Ignored with <paramref name="Pickup"/>: a pickup order has no address.</param>
/// <param name="TypedFee">The delivery fee the cook typed, if any.</param>
public sealed record OrderChange(bool Pickup, long? AddressId, bool LinesChanged, long? TypedFee);

/// <summary>What is fixed on an order once its menu closed.</summary>
public enum OrderChangeLock
{
    /// <summary>Delivery and pickup cannot be swapped.</summary>
    Fulfillment,

    /// <summary>The address stays: the route is planned.</summary>
    Address,
}

/// <summary>
/// What a change of a placed order may do before and after its menu closed (SPEC "Qoidalar", "Yetkazish shartlari"): one
/// place for both halves of the change.
/// </summary>
public static class OrderChangeRules
{
    /// <summary>
    /// The order's own state. Before the close only an accepted order changes. After it the cook may still change or cancel
    /// one that is prepared or on its way (step 13 decision 9: the customer was not in, or refused it); a delivered one is final.
    /// </summary>
    public static bool Editable(OrderStatus status, bool afterClose) => afterClose
        ? status is OrderStatus.Accepted or OrderStatus.Preparing or OrderStatus.OnTheWay
        : status == OrderStatus.Accepted;

    /// <summary>The order goes elsewhere: from delivery to pickup or back, or to another address.</summary>
    public static bool Moves(Order order, OrderChange change)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(change);
        return SwapsPickup(order, change) || (!change.Pickup && change.AddressId != order.AddressId);
    }

    /// <summary>
    /// Before the close: the delivery fee is frozen on the order and computed again from today's terms only when the order
    /// moves, its lines change, or the cook typed another fee where the fee is typed
    /// (<see cref="Delivery.DeliveryRules.TakesTypedFee"/>).
    /// </summary>
    public static bool NeedsNewFee(Order order, OrderChange change, bool takesTypedFee) =>
        Moves(order, change) || change.LinesChanged || (takesTypedFee && change.TypedFee is long typed && typed != order.DeliveryFee);

    /// <summary>After the close: neither the way it is handed over nor the address changes, so the fee stays too.</summary>
    public static OrderChangeLock? LockedAfterClose(Order order, OrderChange change) =>
        !Moves(order, change) ? null
        : SwapsPickup(order, change) ? OrderChangeLock.Fulfillment
        : OrderChangeLock.Address;

    private static bool SwapsPickup(Order order, OrderChange change) => change.Pickup != (order.Fulfillment == OrderFulfillment.Pickup);
}
