using Preppa.Api.Addresses;
using Preppa.Api.Cooks;
using Preppa.Domain.Cooks;
using Preppa.Domain.Delivery;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Orders;

namespace Preppa.Api.Customers;

// The customer Mini App's API (SPEC "Mijoz Mini App'i"). Every response carries only the session customer's own data,
// the cook's public header and the menu; never another customer's rows, never an address's contact person.

/// <param name="BotUsername">The cook's bot (the session's): the map fallback opens its chat to send the location.</param>
/// <param name="Card">Step 16: the cook's card, whole (the customer transfers to it); null: no card, the cart offers no "Karta".</param>
/// <param name="Delivery">19-qadam: the cook's public delivery terms (never the kitchen point).</param>
public sealed record CustomerCookHeader(
    string Name, string? PhotoUrl, string? BotUsername, PaymentCardResponse? Card = null, CustomerDeliveryTerms? Delivery = null);

/// <summary>Where to pick an order up: the cook chose to show it, the point too.</summary>
public sealed record CustomerPickup(string Text, string? Landmark, string? Note, DeliveryPoint? Point);

/// <summary>
/// The cook's delivery terms as a customer sees them: the cart computes the same fee as the server
/// (<see cref="DeliveryRules.Quote"/>, from the address's <see cref="CustomerAddressResponse.DistanceKm"/>). The kitchen
/// point stays on the server.
/// </summary>
/// <param name="MaxRadiusKm">Only in distance mode (a radius means nothing elsewhere).</param>
/// <param name="Pickup">Null: the cook offers no pickup.</param>
public sealed record CustomerDeliveryTerms(
    DeliveryMode Mode,
    long FixedFee,
    long BaseFee,
    long PerKmFee,
    decimal? MaxRadiusKm,
    long? FreeFromSubtotal,
    int? FreeFromPortions,
    decimal? FreeWithinKm,
    CustomerPickup? Pickup)
{
    public static CustomerDeliveryTerms Of(DeliveryTerms terms) => new(
        terms.Mode,
        terms.Mode == DeliveryMode.Fixed ? terms.FixedFee : 0,
        terms.Mode == DeliveryMode.Distance ? terms.BaseFee : 0,
        terms.Mode == DeliveryMode.Distance ? terms.PerKmFee : 0,
        terms.Mode == DeliveryMode.Distance ? terms.MaxRadiusKm : null,
        terms.FreeFromSubtotal,
        terms.FreeFromPortions,
        terms.FreeWithinKm,
        terms.PickupEnabled && terms.PickupText is { } text
            ? new CustomerPickup(text, terms.PickupLandmark, terms.PickupNote, CookDeliveryEndpoints.Point(terms.PickupLat, terms.PickupLng))
            : null);
}

/// <param name="Phone">E.164, once verified (only the bot webhook sets it).</param>
public sealed record CustomerUserResponse(string FirstName, string? Phone, Language Language);

/// <summary>
/// An address as a customer sees it (<see cref="CustomerAddressView"/>): their own personal one, or a shared one they may
/// use; never the contact person or phone of a shared address.
/// </summary>
/// <param name="IsDefault">The profile's default address (pre-selected in the cart).</param>
/// <param name="DistanceKm">
/// Straight-line km from the kitchen (0.1), only when the cook's terms use distance and both points are known; the
/// cart prices it with <see cref="CustomerDeliveryTerms"/>.
/// </param>
public sealed record CustomerAddressResponse(
    long Id,
    AddressKind Kind,
    string Name,
    double? Lat,
    double? Lng,
    string? AddressText,
    string? Entrance,
    string? Floor,
    string? Apartment,
    string? Landmark,
    string? Note,
    bool IsDefault,
    decimal? DistanceKm);

/// <summary>A personal address from the Mini App's form. The point is required (SPEC: no address without a point).</summary>
/// <param name="ClientRequestId">Pressing "Saqlash" twice creates one address (plan decision 4).</param>
public sealed record CustomerAddressRequest(
    Guid? ClientRequestId,
    string? Name,
    double? Lat,
    double? Lng,
    string? AddressText,
    string? Entrance,
    string? Floor,
    string? Apartment,
    string? Landmark,
    string? Note)
{
    public AddressFields Fields => new(Name, Lat, Lng, AddressText, Entrance, Floor, Apartment, Landmark, Note);
}

/// <summary>The copy of the order's address (<c>address_snapshot</c>), without the contact person.</summary>
public sealed record CustomerOrderAddress(
    AddressKind Kind,
    string Name,
    double? Lat,
    double? Lng,
    string? AddressText,
    string? Entrance,
    string? Floor,
    string? Apartment,
    string? Landmark,
    string? Note)
{
    public static CustomerOrderAddress From(AddressSnapshot snapshot) => new(
        snapshot.Kind, snapshot.Name, snapshot.Lat, snapshot.Lng, snapshot.AddressText, snapshot.Entrance, snapshot.Floor,
        snapshot.Apartment, snapshot.Landmark, snapshot.Note);
}

/// <param name="Address">Null until the customer picks one from a group's addresses.</param>
/// <param name="CanMessage">The cook's bot may message the customer (<c>requestWriteAccess</c> or a message to the bot).</param>
/// <param name="RemindersEnabled">The deadline reminder (15 minutes before the close).</param>
public sealed record CustomerProfileResponse(
    long Id, CustomerAddressResponse? Address, bool CanMessage, bool RemindersEnabled);

/// <param name="PhoneVerified">The customer's own contact reached this cook's bot (or they already have a profile here).</param>
/// <param name="Profile">The customer's profile at this cook; null until onboarding creates it.</param>
/// <param name="IsPreview">The cook's own "customer view" session: read-only, it creates no profile and places no order.</param>
public sealed record CustomerMeResponse(
    CustomerCookHeader Cook, CustomerUserResponse User, bool PhoneVerified, CustomerProfileResponse? Profile, bool IsPreview);

/// <summary>Every field optional: only the given ones change.</summary>
/// <param name="AddressId">The new default: the customer's own active personal address, or one linked to <paramref name="Group"/>.</param>
/// <param name="Group">The signed group ref the Mini App was opened with (<c>&lt;groupId&gt;_&lt;signature&gt;</c>).</param>
public sealed record CustomerProfilePatch(
    string? FirstName, Language? Language, bool? RemindersEnabled, long? AddressId, string? Group);

/// <summary>A dish of a set on the customer's menu (step 17).</summary>
public sealed record CustomerSetComponent(long DishId, string Name, DishCategory Category, int Qty, string? PhotoUrl);

/// <param name="DishId">Null on a set row.</param>
/// <param name="Category">Null on a set row.</param>
/// <param name="Remaining">
/// Portions left; null when unlimited. A set: the least of its own and each dish's pool ÷ its count (step 17).
/// </param>
/// <param name="SoldOut">No portions left, or the cook marked it "tugadi"; a set also when one of its dishes ran out.</param>
/// <param name="Components">A set's composition (the menu's copy); null on a dish.</param>
/// <param name="SeparateSum">A set: what its dishes cost one by one on this menu.</param>
/// <param name="Saving">A set: <paramref name="SeparateSum"/> − price, only when positive.</param>
/// <param name="SoldOutReason">A sold-out set: <c>set</c> (the set itself) or the name of the dish that ran out.</param>
public sealed record CustomerMenuItemResponse(
    long Id,
    long? DishId,
    string Name,
    string? Description,
    DishCategory? Category,
    string? PhotoUrl,
    long Price,
    int? Remaining,
    bool SoldOut,
    MenuItemKind Kind = MenuItemKind.Dish,
    long? SetId = null,
    List<CustomerSetComponent>? Components = null,
    long? SeparateSum = null,
    long? Saving = null,
    string? SoldOutReason = null,
    List<string>? Bonuses = null);

/// <summary>One day chip of the customer's menu screen: a published menu from today on (or an earlier one still open).</summary>
/// <param name="AcceptingOrders">Open and before the deadline, by the server's clock.</param>
/// <param name="MyOrderId">The session customer's own live order of this menu, if any (the chip's check mark).</param>
public sealed record CustomerMenuDay(long Id, DateOnly Date, MenuStatus Status, DateTimeOffset DeadlineAt, bool AcceptingOrders, long? MyOrderId);

/// <param name="Today">The Tashkent date by the server's clock: the chips say "Bugun" / "Ertaga" from it, not from the phone's.</param>
/// <param name="Menus">By date, then id.</param>
public sealed record CustomerMenuDaysResponse(DateOnly Today, List<CustomerMenuDay> Menus);

/// <summary>A dish of "Barcha taomlar" (read-only): never the cook's own settings (default portion limit, archived).</summary>
public sealed record CustomerDishResponse(long Id, string Name, string? Description, DishCategory Category, string? PhotoUrl, long Price);

/// <param name="AcceptingOrders">Open and before the deadline, by the server's clock (the timer is display only).</param>
/// <param name="MyOrderId">The customer's live (not cancelled) order of this menu, if any.</param>
public sealed record CustomerMenuResponse(
    long Id,
    DateOnly Date,
    DateTimeOffset DeadlineAt,
    DateTimeOffset? DeliveryFrom,
    DateTimeOffset? DeliveryTo,
    MenuStatus Status,
    bool AcceptingOrders,
    List<CustomerMenuItemResponse> Items,
    long? MyOrderId,
    MenuSellMode SellMode = MenuSellMode.Separate);

/// <param name="AddressId">Null: the profile's default address (ignored with pickup).</param>
/// <param name="Group">The signed group ref the Mini App was opened with: its shared addresses may be chosen.</param>
/// <param name="Fulfillment"><c>pickup</c>: no address, no fee (19-qadam); otherwise delivered by the cook's terms (taxi included).</param>
/// <param name="Expected">What the cart showed; another cost now is 409 <c>cost_changed</c> with <c>cost</c>. Null: not checked.</param>
/// <param name="WebCart">The token of the site's cart this order began as: only marks where it came from.</param>
public sealed record CustomerPlaceOrderRequest(
    Guid ClientRequestId, List<OrderLineRequest>? Items, OrderPaymentMethod PaymentMethod, string? Comment, long? AddressId = null, string? Group = null,
    OrderFulfillment? Fulfillment = null, OrderCost? Expected = null, string? WebCart = null);

/// <param name="AddressId">Null: the order keeps its address (and its copy); from pickup back to delivery, the profile's default.</param>
/// <param name="Fulfillment">Null: unchanged; <c>pickup</c> or <c>delivery</c> to switch.</param>
/// <param name="ExpectedVersion">The <see cref="CustomerOrderResponse.Version"/> the cart was filled from; another one now is 409 <c>order_changed</c>. Null: not checked.</param>
/// <param name="Expected"><inheritdoc cref="CustomerPlaceOrderRequest" path="/param[@name='Expected']"/></param>
public sealed record CustomerChangeOrderRequest(
    List<OrderLineRequest>? Items, OrderPaymentMethod PaymentMethod, string? Comment, long? AddressId = null, string? Group = null,
    OrderFulfillment? Fulfillment = null, string? ExpectedVersion = null, OrderCost? Expected = null);

/// <param name="DishId">Null on a set line (step 17).</param>
/// <param name="Components">A set line's composition (the menu's copy); null on a dish line.</param>
public sealed record CustomerOrderItemResponse(
    long MenuItemId, long? DishId, string Name, int Qty, long UnitPrice, long LineTotal,
    MenuItemKind Kind = MenuItemKind.Dish, long? SetId = null, List<MenuSetComponentResponse>? Components = null, List<string>? Bonuses = null);

/// <param name="Editable">Accepted, and the menu still takes orders: the customer may change or cancel it.</param>
/// <param name="AddressId">Null on pickup: <paramref name="Address"/> is then the pickup place.</param>
/// <param name="CustomerPaysDriver">Taxi: the customer pays the driver on top of <paramref name="Total"/>.</param>
/// <param name="ReadyAt">Pickup: the cook said "Tayyor".</param>
/// <param name="Version">What an edit sends back as <c>expectedVersion</c> (<see cref="OrderVersion"/>).</param>
public sealed record CustomerOrderResponse(
    long Id,
    long MenuId,
    DateOnly MenuDate,
    DateTimeOffset DeadlineAt,
    OrderStatus Status,
    bool Editable,
    long? AddressId,
    string AddressName,
    CustomerOrderAddress Address,
    List<CustomerOrderItemResponse> Items,
    long Subtotal,
    long DeliveryFee,
    long Discount,
    long Total,
    OrderPaymentMethod PaymentMethod,
    PaidStatus PaidStatus,
    string? Comment,
    DateTimeOffset CreatedAt,
    List<CustomerReceiptResponse> Receipts,
    int ReceiptAttemptsLeft,
    OrderFulfillment Fulfillment = OrderFulfillment.Delivery,
    decimal? DeliveryKm = null,
    bool CustomerPaysDriver = false,
    DateTimeOffset? ReadyAt = null,
    string? Version = null);

/// <summary>A card receipt the customer sent (step 16), as the customer sees it; newest first on the order.</summary>
/// <param name="CardLast4">The cook's card when it was sent (the card may have changed since).</param>
/// <param name="RejectReason">The cook's plain-text reason; shown as text, never as markup.</param>
/// <param name="RejectedBySystem">
/// Rejected by the system, not the cook: the order was cancelled or is no longer paid by card (the Mini App says so instead
/// of "the cook turned it down").
/// </param>
public sealed record CustomerReceiptResponse(
    long Id,
    Preppa.Domain.Finance.ReceiptStatus Status,
    long AmountAtUpload,
    string? CardLast4,
    string? CardHolder,
    string? RejectReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DecidedAt,
    bool RejectedBySystem = false);

public sealed record CustomerPlacedOrderResponse(CustomerOrderResponse Order);

/// <param name="NextBefore">Pass as <c>before</c> for older orders; null on the last page.</param>
public sealed record CustomerOrdersPage(List<CustomerOrderResponse> Orders, long? NextBefore);

/// <param name="Bank">Step 16: the card's bank, optional.</param>
public sealed record PaymentCardResponse(string Number, string? Holder, string? Bank = null);

/// <summary>"To'lanmagan" (SPEC "Tarix va balans"): <c>CustomerDebt.ForCustomerAsync</c>.</summary>
/// <param name="Debt">Whole so'm not paid yet; cash a courier took counts as paid (2026-12-08).</param>
/// <param name="Card">The card the cook asks customers to pay to ("To'lash" copies its number).</param>
public sealed record CustomerBalanceResponse(long Debt, PaymentCardResponse? Card);
