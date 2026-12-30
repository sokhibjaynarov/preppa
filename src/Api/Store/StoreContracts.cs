using Preppa.Api.Cooks;
using Preppa.Api.Customers;
using Preppa.Domain.Cooks;
using Preppa.Domain.Delivery;
using Preppa.Domain.Menus;

namespace Preppa.Api.Store;

// What anybody on the internet sees of a cook (21-qadam). Records of their own, not the Mini App's: a field added there for
// a customer must not appear here by itself. StorePrivacyTests lists every field; a new one is a decision.

/// <summary>
/// The cook's delivery terms on the public site. <paramref name="Pickup"/> only says that it is possible: the place is
/// often the cook's home, so it shows in Telegram, to a customer who orders.
/// </summary>
public sealed record StoreDeliveryTerms(
    DeliveryMode Mode,
    long FixedFee,
    long BaseFee,
    long PerKmFee,
    decimal? MaxRadiusKm,
    long? FreeFromSubtotal,
    int? FreeFromPortions,
    decimal? FreeWithinKm,
    bool Pickup)
{
    public static StoreDeliveryTerms Of(DeliveryTerms terms)
    {
        var shown = CustomerDeliveryTerms.Of(terms);
        return new(
            shown.Mode, shown.FixedFee, shown.BaseFee, shown.PerKmFee, shown.MaxRadiusKm, shown.FreeFromSubtotal, shown.FreeFromPortions,
            shown.FreeWithinKm, shown.Pickup is not null);
    }
}

/// <param name="AcceptingOrders">Open and before the deadline, by the server's clock.</param>
/// <param name="OrderUrl">Opens this day's menu in the cook's bot; null: no orders for it now, or the cook has no working bot.</param>
public sealed record StoreDay(long Id, DateOnly Date, MenuStatus Status, DateTimeOffset DeadlineAt, bool AcceptingOrders, string? OrderUrl);

/// <param name="BotUsername">Where the order is finished; null while the cook has no working bot: the site then takes no orders.</param>
/// <param name="Today">The Tashkent date by the server's clock.</param>
/// <param name="Days">The published menus from today on, by date.</param>
public sealed record StoreResponse(
    string Name,
    string? PhotoUrl,
    string? About,
    string? District,
    string? InstagramUrl,
    SiteAccent Accent,
    string? BotUsername,
    StoreDeliveryTerms Delivery,
    DateOnly Today,
    List<StoreDay> Days);

/// <summary>A dish of a set on the menu.</summary>
public sealed record StoreSetComponent(long DishId, string Name, DishCategory Category, int Qty, string? PhotoUrl);

/// <summary>A row of the menu: <see cref="CustomerMenuItemResponse"/> says what each field means.</summary>
public sealed record StoreMenuItem(
    long Id,
    MenuItemKind Kind,
    long? DishId,
    long? SetId,
    string Name,
    string? Description,
    DishCategory? Category,
    string? PhotoUrl,
    long Price,
    int? Remaining,
    bool SoldOut,
    string? SoldOutReason,
    List<StoreSetComponent>? Components,
    long? SeparateSum,
    long? Saving,
    List<string> Bonuses)
{
    public static StoreMenuItem Of(CustomerMenuItemResponse item) => new(
        item.Id, item.Kind, item.DishId, item.SetId, item.Name, item.Description, item.Category, item.PhotoUrl, item.Price, item.Remaining,
        item.SoldOut, item.SoldOutReason,
        item.Components?.Select(part => new StoreSetComponent(part.DishId, part.Name, part.Category, part.Qty, part.PhotoUrl)).ToList(),
        item.SeparateSum, item.Saving, item.Bonuses ?? []);
}

public sealed record StoreMenuResponse(
    long Id,
    DateOnly Date,
    DateTimeOffset DeadlineAt,
    DateTimeOffset? DeliveryFrom,
    DateTimeOffset? DeliveryTo,
    MenuStatus Status,
    bool AcceptingOrders,
    MenuSellMode SellMode,
    List<StoreMenuItem> Items)
{
    public static StoreMenuResponse Of(CustomerMenuResponse menu) => new(
        menu.Id, menu.Date, menu.DeadlineAt, menu.DeliveryFrom, menu.DeliveryTo, menu.Status, menu.AcceptingOrders, menu.SellMode,
        [.. menu.Items.Select(StoreMenuItem.Of)]);
}

/// <summary>A dish of "Barcha taomlar": only a menu's dishes can be ordered.</summary>
public sealed record StoreDish(long Id, string Name, string? Description, DishCategory Category, string? PhotoUrl, long Price)
{
    public static StoreDish Of(CustomerDishResponse dish) => new(dish.Id, dish.Name, dish.Description, dish.Category, dish.PhotoUrl, dish.Price);
}

/// <param name="ClientRequestId">The visitor's cart: saving it again changes the same one, and its link stays.</param>
public sealed record StoreCartRequest(long MenuId, List<WebCartLine>? Lines, Guid ClientRequestId);

/// <param name="TelegramUrl">Opens the cook's bot with this cart.</param>
public sealed record StoreCartResponse(string TelegramUrl);

public enum StoreEventKind
{
    /// <summary>A person touched the page, the first time in this window today.</summary>
    Visit,

    /// <summary>The button to Telegram was tapped with a cart.</summary>
    Handoff,
}

public sealed record StoreEventRequest(StoreEventKind Kind);
