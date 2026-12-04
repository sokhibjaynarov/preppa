using Oshpazim.Api.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Users;

namespace Oshpazim.Api.Customers;

// The customer Mini App's API (SPEC "Mijoz Mini App'i"). Every response carries only the session customer's own data,
// the cook's public header and the menu; never another customer's rows, never an office's contact person.

/// <param name="CreditAllowed">The cook takes credit ("nasiya") orders.</param>
public sealed record CustomerCookHeader(string Name, string? PhotoUrl, bool CreditAllowed);

/// <param name="Phone">E.164, once verified (only the bot webhook sets it).</param>
public sealed record CustomerUserResponse(string FirstName, string? Phone, Language Language);

/// <summary>An office as a customer sees it: no contact person, no phone.</summary>
public sealed record CustomerOfficeResponse(long Id, string Name, string? Address, string? FloorNote, long DeliveryFee);

/// <param name="Office">Null until the customer picks one from a group's offices.</param>
/// <param name="CanMessage">The cook's bot may message the customer (<c>requestWriteAccess</c> or a message to the bot).</param>
public sealed record CustomerProfileResponse(long Id, CustomerOfficeResponse? Office, bool CanMessage, bool RemindersEnabled);

/// <param name="PhoneVerified">The customer's own contact reached this cook's bot (or they already have a profile here).</param>
/// <param name="Profile">The customer's profile at this cook; null until onboarding creates it.</param>
/// <param name="IsPreview">The cook's own "customer view" session: read-only, it creates no profile and places no order.</param>
public sealed record CustomerMeResponse(
    CustomerCookHeader Cook, CustomerUserResponse User, bool PhoneVerified, CustomerProfileResponse? Profile, bool IsPreview);

/// <summary>Every field optional: only the given ones change.</summary>
/// <param name="OfficeId">One of the offices linked to <paramref name="Group"/> (the signed group ref).</param>
/// <param name="Group">The signed group ref the Mini App was opened with (<c>&lt;groupId&gt;_&lt;signature&gt;</c>).</param>
public sealed record CustomerProfilePatch(string? FirstName, Language? Language, bool? RemindersEnabled, long? OfficeId, string? Group);

/// <param name="Comment">What the customer wants the cook to know: the office name, the address.</param>
/// <param name="Group">The signed group ref, if the Mini App was opened from a group post.</param>
public sealed record OfficeRequestBody(string? Comment, string? Group);

/// <param name="Remaining">Portions left; null when the dish has no limit.</param>
/// <param name="SoldOut">No portions left, or the cook marked it "tugadi".</param>
public sealed record CustomerMenuItemResponse(
    long Id, long DishId, string Name, string? Description, DishCategory Category, string? PhotoUrl, long Price, int? Remaining, bool SoldOut);

/// <summary>The customer's own office today: "IT ofis, 3-qavat: 7/10 — yana 3 ta buyurtma bo'lsa, yetkazish tekin".</summary>
/// <param name="Orders">The office's live orders of this menu (every customer's, counted only).</param>
public sealed record CustomerOfficeProgress(long OfficeId, string Name, string? FloorNote, int Orders, List<BonusProgress> Bonuses);

/// <param name="AcceptingOrders">Open and before the deadline, by the server's clock (the timer is display only).</param>
/// <param name="Progress">The bonus progress of the customer's own office; null without a profile office.</param>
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
    CustomerOfficeProgress? Progress,
    long? MyOrderId);

/// <summary>The office is the customer's profile office; it changes in the profile, not per order.</summary>
public sealed record CustomerPlaceOrderRequest(
    Guid ClientRequestId, List<OrderLineRequest>? Items, OrderPaymentMethod PaymentMethod, string? Comment);

public sealed record CustomerChangeOrderRequest(List<OrderLineRequest>? Items, OrderPaymentMethod PaymentMethod, string? Comment);

public sealed record CustomerOrderItemResponse(long MenuItemId, long DishId, string Name, int Qty, long UnitPrice, long LineTotal);

/// <param name="Editable">Accepted, and the menu still takes orders: the customer may change or cancel it.</param>
public sealed record CustomerOrderResponse(
    long Id,
    long MenuId,
    DateOnly MenuDate,
    DateTimeOffset DeadlineAt,
    OrderStatus Status,
    bool Editable,
    long OfficeId,
    string OfficeName,
    List<CustomerOrderItemResponse> Items,
    long Subtotal,
    long DeliveryFee,
    long Discount,
    long Total,
    OrderPaymentMethod PaymentMethod,
    PaidStatus PaidStatus,
    string? Comment,
    DateTimeOffset CreatedAt);

/// <param name="CreditLimitExceeded">Accepted over the credit limit (the cook only warns).</param>
public sealed record CustomerPlacedOrderResponse(CustomerOrderResponse Order, bool CreditLimitExceeded);

/// <param name="NextBefore">Pass as <c>before</c> for older orders; null on the last page.</param>
public sealed record CustomerOrdersPage(List<CustomerOrderResponse> Orders, long? NextBefore);

public sealed record PaymentCardResponse(string Number, string? Holder);

/// <summary>"Qarzim" (SPEC "Tarix va balans"), computed like the credit limit check (<c>CustomerDebt</c>).</summary>
/// <param name="Debt">Whole so'm owed: ledger debt plus open credit orders not in the ledger yet.</param>
/// <param name="LedgerBalance">The ledger sum: negative is debt, positive is paid ahead.</param>
/// <param name="OpenCreditOrders">Open credit orders not in the ledger yet.</param>
/// <param name="CreditLimit">The cook's credit limit for this customer; null means none.</param>
/// <param name="Card">The card the cook asks customers to pay to ("Qarzni to'lash" copies its number).</param>
public sealed record CustomerBalanceResponse(long Debt, long LedgerBalance, long OpenCreditOrders, long? CreditLimit, PaymentCardResponse? Card);
