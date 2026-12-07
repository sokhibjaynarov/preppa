using Oshpazim.Api.Addresses;
using Oshpazim.Api.Cooks;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Users;

namespace Oshpazim.Api.Customers;

// The customer Mini App's API (SPEC "Mijoz Mini App'i"). Every response carries only the session customer's own data,
// the cook's public header and the menu; never another customer's rows, never an address's contact person.

/// <param name="CreditAllowed">The cook takes credit ("nasiya") orders.</param>
/// <param name="BotUsername">The cook's bot (the session's): the map fallback opens its chat to send the location.</param>
/// <param name="DebtRemindersEnabled">The cook sends the weekly debt reminder: the profile shows its switch only then.</param>
/// <param name="Card">Step 16: the cook's card, whole (the customer transfers to it); null: no card, the cart offers no "Karta".</param>
public sealed record CustomerCookHeader(
    string Name, string? PhotoUrl, bool CreditAllowed, string? BotUsername, bool DebtRemindersEnabled, PaymentCardResponse? Card = null);

/// <param name="Phone">E.164, once verified (only the bot webhook sets it).</param>
public sealed record CustomerUserResponse(string FirstName, string? Phone, Language Language);

/// <summary>
/// An address as a customer sees it (<see cref="CustomerAddressView"/>): their own personal one, or a shared one they may
/// use; never the contact person or phone of a shared address.
/// </summary>
/// <param name="DeliveryFee">Shared: the address's fee; personal: the cook's default fee.</param>
/// <param name="IsDefault">The profile's default address (pre-selected in the cart).</param>
/// <param name="HasBonuses">A shared address with an active bonus rule (the cart's bonus note); never for a personal one.</param>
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
    long DeliveryFee,
    bool IsDefault,
    bool HasBonuses);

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
/// <param name="DebtRemindersEnabled">The cook's weekly debt reminder may reach the customer (on unless they turned it off).</param>
public sealed record CustomerProfileResponse(
    long Id, CustomerAddressResponse? Address, bool CanMessage, bool RemindersEnabled, bool DebtRemindersEnabled);

/// <param name="PhoneVerified">The customer's own contact reached this cook's bot (or they already have a profile here).</param>
/// <param name="Profile">The customer's profile at this cook; null until onboarding creates it.</param>
/// <param name="IsPreview">The cook's own "customer view" session: read-only, it creates no profile and places no order.</param>
public sealed record CustomerMeResponse(
    CustomerCookHeader Cook, CustomerUserResponse User, bool PhoneVerified, CustomerProfileResponse? Profile, bool IsPreview);

/// <summary>Every field optional: only the given ones change.</summary>
/// <param name="AddressId">The new default: the customer's own active personal address, or one linked to <paramref name="Group"/>.</param>
/// <param name="Group">The signed group ref the Mini App was opened with (<c>&lt;groupId&gt;_&lt;signature&gt;</c>).</param>
/// <param name="DebtRemindersEnabled">The weekly debt reminder for this customer at this cook only.</param>
public sealed record CustomerProfilePatch(
    string? FirstName, Language? Language, bool? RemindersEnabled, long? AddressId, string? Group, bool? DebtRemindersEnabled);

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
    string? SoldOutReason = null);

/// <summary>The customer's own shared address today: "IT Park, 3-qavat: 7/10 — yana 3 ta buyurtma bo'lsa, yetkazish tekin".</summary>
/// <param name="Orders">The address's live orders of this menu (every customer's, counted only).</param>
public sealed record CustomerAddressProgress(long AddressId, string Name, string? Floor, int Orders, List<BonusProgress> Bonuses);

/// <param name="AcceptingOrders">Open and before the deadline, by the server's clock (the timer is display only).</param>
/// <param name="Progress">The bonus progress of the customer's default address; null without one or when it is personal (no bonuses).</param>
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
    CustomerAddressProgress? Progress,
    long? MyOrderId,
    MenuSellMode SellMode = MenuSellMode.Separate);

/// <param name="AddressId">Null: the profile's default address.</param>
/// <param name="Group">The signed group ref the Mini App was opened with: its shared addresses may be chosen.</param>
public sealed record CustomerPlaceOrderRequest(
    Guid ClientRequestId, List<OrderLineRequest>? Items, OrderPaymentMethod PaymentMethod, string? Comment, long? AddressId = null, string? Group = null);

/// <param name="AddressId">Null: the order keeps its address (and its copy).</param>
public sealed record CustomerChangeOrderRequest(
    List<OrderLineRequest>? Items, OrderPaymentMethod PaymentMethod, string? Comment, long? AddressId = null, string? Group = null);

/// <param name="DishId">Null on a set line (step 17).</param>
/// <param name="Components">A set line's composition (the menu's copy); null on a dish line.</param>
public sealed record CustomerOrderItemResponse(
    long MenuItemId, long? DishId, string Name, int Qty, long UnitPrice, long LineTotal,
    MenuItemKind Kind = MenuItemKind.Dish, long? SetId = null, List<MenuSetComponentResponse>? Components = null);

/// <param name="Editable">Accepted, and the menu still takes orders: the customer may change or cancel it.</param>
public sealed record CustomerOrderResponse(
    long Id,
    long MenuId,
    DateOnly MenuDate,
    DateTimeOffset DeadlineAt,
    OrderStatus Status,
    bool Editable,
    long AddressId,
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
    int ReceiptAttemptsLeft);

/// <summary>A card receipt the customer sent (step 16), as the customer sees it; newest first on the order.</summary>
/// <param name="CardLast4">The cook's card when it was sent (the card may have changed since).</param>
/// <param name="RejectReason">The cook's plain-text reason; shown as text, never as markup.</param>
public sealed record CustomerReceiptResponse(
    long Id,
    Oshpazim.Domain.Finance.ReceiptStatus Status,
    long AmountAtUpload,
    string? CardLast4,
    string? CardHolder,
    string? RejectReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DecidedAt);

/// <param name="CreditLimitExceeded">Accepted over the credit limit (the cook only warns).</param>
public sealed record CustomerPlacedOrderResponse(CustomerOrderResponse Order, bool CreditLimitExceeded);

/// <param name="NextBefore">Pass as <c>before</c> for older orders; null on the last page.</param>
public sealed record CustomerOrdersPage(List<CustomerOrderResponse> Orders, long? NextBefore);

/// <param name="Bank">Step 16: the card's bank, optional.</param>
public sealed record PaymentCardResponse(string Number, string? Holder, string? Bank = null);

/// <summary>"Qarzim" (SPEC "Tarix va balans"), computed like the credit limit check (<c>CustomerDebt</c>).</summary>
/// <param name="Debt">Whole so'm owed: ledger debt plus open credit orders not in the ledger yet.</param>
/// <param name="LedgerBalance">The ledger sum: negative is debt, positive is paid ahead.</param>
/// <param name="OpenCreditOrders">Open credit orders not in the ledger yet.</param>
/// <param name="CreditLimit">The cook's credit limit for this customer; null means none.</param>
/// <param name="Card">The card the cook asks customers to pay to ("Qarzni to'lash" copies its number).</param>
public sealed record CustomerBalanceResponse(long Debt, long LedgerBalance, long OpenCreditOrders, long? CreditLimit, PaymentCardResponse? Card);
