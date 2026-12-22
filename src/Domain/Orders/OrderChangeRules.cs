using Preppa.Domain.Menus;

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
/// What a change of a placed order may do before and after its menu closed (SPEC "Qoidalar", "Yetkazish shartlari"), and
/// how long after the close the cook may still add, change or cancel one: one place for all of it.
/// </summary>
public static class OrderChangeRules
{
    /// <summary>The Tashkent days after the menu's own on which the cook still adds an order to the closed menu.</summary>
    public const int AddDays = 1;

    /// <summary>The Tashkent days after the menu's own on which the cook still changes or cancels its orders.</summary>
    public const int ChangeDays = 7;

    /// <summary>
    /// A closed menu takes the cook's late order until the end of the next day: an older one is reported and billed, and an
    /// order nobody can deliver any more would only move those numbers.
    /// </summary>
    public static bool MayStillAdd(DateOnly menuDate, DateTimeOffset now) => TashkentTime.Today(now) <= menuDate.AddDays(AddDays);

    /// <summary>A closed menu's orders are changed and cancelled until the end of the seventh day after it.</summary>
    public static bool MayStillChange(DateOnly menuDate, DateTimeOffset now) => TashkentTime.Today(now) <= menuDate.AddDays(ChangeDays);

    /// <summary>What the cook's panel offers: an order for this menu now. An open menu goes by its deadline alone.</summary>
    public static bool CookCanAdd(DailyMenu menu, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return TakesOrders(menu, now) || (ClosedOrDue(menu) && MayStillAdd(menu.Date, now));
    }

    /// <summary>What the cook's panel offers: changing or cancelling an order in this state now.</summary>
    public static bool CookCanChange(OrderStatus status, DailyMenu menu, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return TakesOrders(menu, now)
            ? Editable(status, afterClose: false)
            : ClosedOrDue(menu) && MayStillChange(menu.Date, now) && Editable(status, afterClose: true);
    }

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

    private static bool TakesOrders(DailyMenu menu, DateTimeOffset now) => menu.Status == MenuStatus.Open && now < menu.DeadlineAt;

    /// <summary>Closed, or about to be: the cook's action on a menu past its deadline closes it first.</summary>
    private static bool ClosedOrDue(DailyMenu menu) => menu.Status is MenuStatus.Open or MenuStatus.Closed;

    private static bool SwapsPickup(Order order, OrderChange change) => change.Pickup != (order.Fulfillment == OrderFulfillment.Pickup);
}
