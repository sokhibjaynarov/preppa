using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Orders;

namespace Oshpazim.Api.Courier;

/// <summary>
/// The courier page (SPEC "Kuryer" 3, step 13 decision 14): a whitelist built field by field, never an entity or a
/// cook DTO. No comment, gift, price, fee, balance, payment method or card; a customer's phone only at their own
/// personal address. <c>CourierPageTests.ResponseFields_AreTheWhitelist</c> fails when a field is added.
/// </summary>
/// <param name="Language">The cook's language ("uz" or "ru"): the page speaks it (decision 15).</param>
/// <param name="Started">"Yo'lga chiqdim" was pressed on this link.</param>
public sealed record CourierPageResponse(
    string Language,
    string CookName,
    string? CourierName,
    DateOnly MenuDate,
    DateTimeOffset ExpiresAt,
    bool Started,
    IReadOnlyList<CourierStopResponse> Stops);

/// <summary>
/// One stop of the link, from its orders' address copy. <see cref="Phone"/>: the contact person's at a shared address,
/// the owner's (<c>users.phone</c>) at a personal one, null when there is none (no call button).
/// <see cref="Cash"/>: what is left to collect in cash here.
/// </summary>
public sealed record CourierStopResponse(
    long AddressId,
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
    string? ContactName,
    string? Phone,
    long Cash,
    IReadOnlyList<CourierOrderResponse> Orders);

/// <param name="Cash">Paid in cash on delivery (a card or credit order: "naqd yo'q", nothing to collect).</param>
/// <param name="Remaining">Cash still to collect for this order (0 for card and credit), from the ledger.</param>
/// <param name="Marked">What the courier entered and the cook has not confirmed yet; null when nothing is pending.</param>
public sealed record CourierOrderResponse(
    long Id,
    string CustomerName,
    IReadOnlyList<CourierLineResponse> Lines,
    OrderStatus Status,
    bool Cash,
    long Remaining,
    long? Marked);

public sealed record CourierLineResponse(string Name, int Qty);

public sealed record CourierDeliverRequest(long[]? OrderIds, long? AddressId);

public sealed record CourierCashRequest(long OrderId, long Amount, Guid ClientRequestId);
