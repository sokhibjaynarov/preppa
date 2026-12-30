using Preppa.Domain;
using Preppa.Domain.Delivery;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Users;

namespace Preppa.Infrastructure.Orders;

public sealed record OrderLine(long MenuItemId, int Qty);

/// <summary>
/// An order line refused for portions (step 17). <paramref name="Reason"/>: null for a dish line; for a set line
/// <see cref="Domain.Menus.PortionPool.SetReason"/> when the set row itself ran out, else the name of the component dish
/// that ran out ("Lag'mon tugadi").
/// </summary>
public sealed record SoldOutLine(long MenuItemId, string? Reason);

/// <summary>
/// What an order costs its customer: <paramref name="Total"/> to the cook, and with
/// <paramref name="CustomerPaysDriver"/> the taxi besides (its price is in no total).
/// </summary>
public sealed record OrderCost(long Total, bool CustomerPaysDriver)
{
    public static OrderCost Of(Order order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return new OrderCost(order.Total, order.CustomerPaysDriver);
    }
}

public sealed record PlaceOrderRequest(
    Guid ClientRequestId,
    long MenuId,
    long CookCustomerId,
    long? AddressId,
    IReadOnlyList<OrderLine> Lines,
    OrderPaymentMethod PaymentMethod,
    string? Comment,
    long CreatedBy)
{
    /// <summary>
    /// The cook's late phone order (SPEC "Qoidalar", step 7): also accepted on a closed (not yet delivered) menu, until the
    /// end of the next day (<see cref="OrderChangeRules.MayStillAdd"/>); its ledger charge is written at once.
    /// </summary>
    public bool AllowClosedMenu { get; init; }

    /// <inheritdoc cref="ChangeOrderRequest.Pickup"/>
    public bool Pickup { get; init; }

    /// <inheritdoc cref="ChangeOrderRequest.ManualDeliveryFee"/>
    public long? ManualDeliveryFee { get; init; }

    /// <inheritdoc cref="ChangeOrderRequest.AllowedSharedAddressIds"/>
    public IReadOnlySet<long>? AllowedSharedAddressIds { get; init; }

    /// <inheritdoc cref="ChangeOrderRequest.Expected"/>
    public OrderCost? Expected { get; init; }

    public OrderSource? Source { get; init; }
}

public sealed record ChangeOrderRequest(
    long? AddressId,
    IReadOnlyList<OrderLine> Lines,
    OrderPaymentMethod PaymentMethod,
    string? Comment)
{
    /// <summary>
    /// The customer's Mini App (SPEC "Mijoz manzili qanday tanlanadi"): the shared addresses linked to the signed group
    /// ref of the request, empty without one; besides these, only the customer's own default shared address and their
    /// own active personal addresses are allowed. Null for the cook: any active shared address.
    /// </summary>
    public IReadOnlySet<long>? AllowedSharedAddressIds { get; init; }

    /// <summary>The customer picks the order up (19-qadam): no address, no fee; the cook must offer pickup.</summary>
    public bool Pickup { get; init; }

    /// <summary>
    /// The cook's phone order only: the fee typed for an address without a map point in distance mode (0 – 1 000 000).
    /// </summary>
    public long? ManualDeliveryFee { get; init; }

    /// <summary>
    /// The <see cref="OrderVersion"/> the form was opened with: another one now is <see cref="OrderError.OrderChanged"/>.
    /// Null (an app opened before the release): not checked.
    /// </summary>
    public string? ExpectedVersion { get; init; }

    /// <summary>
    /// What the customer agreed to pay. When the cook changed the delivery terms meanwhile, it costs something else:
    /// <see cref="OrderError.CostChanged"/>, nothing is written. Null (the cook, an app opened before the release): not
    /// checked.
    /// </summary>
    public OrderCost? Expected { get; init; }
}

public enum OrderError
{
    /// <summary>No client_request_id, no lines, a duplicate line, a quantity outside 1–99, or a comment that is too long.</summary>
    InvalidRequest,
    MenuNotFound,
    MenuNotOpen,
    DeadlinePassed,

    /// <summary>The menu closed too long ago for the cook to add, change or cancel its orders (<see cref="OrderChangeRules"/>).</summary>
    MenuFinished,
    CustomerNotFound,

    /// <summary>The customer's data was erased (<see cref="CustomerEraser"/>): their orders are only history.</summary>
    CustomerForgotten,
    AddressNotFound,
    ItemNotOnMenu,

    /// <summary>A line's portions ran out, or the cook marked the dish "tugadi".</summary>
    SoldOut,

    /// <summary>The customer already has a live order for this menu (<see cref="OrderResult.ExistingOrderId"/>).</summary>
    AlreadyOrdered,

    /// <summary>
    /// The client_request_id belongs to an order this tenant cannot see, or to one that was cancelled since: the next try
    /// needs a new id.
    /// </summary>
    RequestIdInUse,
    OrderNotFound,

    /// <summary>The order is cancelled or already past "accepted".</summary>
    OrderNotEditable,

    /// <summary>
    /// The order is not what the form showed any more (<see cref="ChangeOrderRequest.ExpectedVersion"/>): somebody else
    /// changed it, or its menu closed.
    /// </summary>
    OrderChanged,

    /// <summary>
    /// The order costs something else than the customer saw (<see cref="ChangeOrderRequest.Expected"/>):
    /// <see cref="OrderResult.Cost"/> is what it costs now.
    /// </summary>
    CostChanged,

    /// <summary>After the close the address (and so the delivery fee) cannot change (step 10, decision 6).</summary>
    OrderAddressLocked,

    /// <summary>Step 16: the cook confirmed the order's card receipt; the customer can no longer change or cancel it.</summary>
    ReceiptConfirmed,

    /// <summary>19-qadam: the address is farther from the kitchen than the cook delivers.</summary>
    OutsideRadius,

    /// <summary>Pickup asked for, but the cook does not offer it.</summary>
    PickupUnavailable,

    /// <summary>A delivery without an address.</summary>
    AddressRequired,

    /// <summary>After the close, delivery and pickup cannot be swapped (the fee stays as it was).</summary>
    OrderFulfillmentLocked,

    /// <summary>Distance mode and an address without a map point: the cook types the fee.</summary>
    DeliveryPointRequired,

    /// <summary>"Tayyor" is for pickup orders only.</summary>
    OrderNotPickup,

    /// <summary>"Tayyor"/"Berildi" only once the menu closed (the order is being prepared or on its way).</summary>
    OrderNotPreparing,

    /// <summary>A delivery is marked delivered by the courier's list, not by "Berildi".</summary>
    OrderNeedsCourier,
}

public sealed record OrderResult
{
    public Order? Order { get; init; }

    /// <summary>False when an earlier request with the same client_request_id already created the order.</summary>
    public bool Created { get; init; }

    public OrderError? Error { get; init; }

    public long? ExistingOrderId { get; init; }

    /// <summary>With <see cref="OrderError.CostChanged"/>: what the order would cost.</summary>
    public OrderCost? Cost { get; init; }

    /// <summary>The order lines (menu item ids, in request order) refused for portions; a set line when any of its dishes ran out.</summary>
    public IReadOnlyList<long> SoldOutMenuItemIds { get; init; } = [];

    /// <summary><see cref="SoldOutMenuItemIds"/> with the reason of each (step 17).</summary>
    public IReadOnlyList<SoldOutLine> SoldOutLines { get; init; } = [];

    /// <summary>Placed or cancelled on a closed menu (after the deadline summary): the cook gets a separate note.</summary>
    public bool AfterClose { get; init; }

    /// <summary>
    /// The order's total before a change the customer is told about (old → new) when it moves it: one after the close
    /// (step 10), and one before it of an order whose card receipt the cook confirmed. Null: nobody is told.
    /// </summary>
    public long? PreviousTotal { get; init; }

    /// <summary>
    /// Goes back to the customer with this cancel or edit; 0 when nothing was paid over the total. After the close it is
    /// this one's <c>refund</c> ledger entry; before it, all that a confirmed receipt covers over the new total (the close
    /// writes the payment and the refund).
    /// </summary>
    public long Refunded { get; init; }

    /// <summary>"Tayyor"/"Berildi": false when the order already was (a repeated tap sends nothing).</summary>
    public bool Changed { get; init; }

    internal static OrderResult Fail(OrderError error) => new() { Error = error };
}

/// <summary>What a request may hold, the same for a new order and a change; anything else is <see cref="OrderError.InvalidRequest"/>.</summary>
internal static class OrderInput
{
    public const int MaxQtyPerLine = 99;

    public const int MaxLines = 30;

    public const int MaxCommentLength = 500;

    public static bool IsValid(IReadOnlyList<OrderLine> lines, string? comment) =>
        lines.Count is > 0 and <= MaxLines
        && lines.All(line => line.Qty is > 0 and <= MaxQtyPerLine)
        && lines.Select(line => line.MenuItemId).Distinct().Count() == lines.Count
        && (comment is null || comment.Length <= MaxCommentLength);

    public static string? NormalizeComment(string? comment) => SingleLine.Of(comment);

    public static bool ValidManualFee(long? fee) => fee is null or >= 0 and <= DeliveryRules.MaxFee;
}
