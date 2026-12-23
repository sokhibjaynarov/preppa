using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Telegram;
using Preppa.Domain;
using Preppa.Domain.Addresses;
using Preppa.Domain.Cooks;
using Preppa.Domain.Delivery;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Deadlines;

/// <summary>One live order as the summary lists it.</summary>
/// <param name="AddressId">Null for pickup (19-qadam): packed under "Olib ketish", never a delivery stop.</param>
/// <param name="CashToCollect">What is still to be collected in cash (<see cref="OrderDue.CashToCollect"/>).</param>
/// <param name="ByCourier">It rides with a courier (<see cref="CourierLinkRules.ByCourier"/>): no taxi, no pickup.</param>
public sealed record SummaryOrder(
    long Id,
    long? AddressId,
    string CustomerName,
    IReadOnlyList<SummaryLine> Lines,
    string? Comment,
    long Total,
    OrderPaymentMethod PaymentMethod,
    PaidStatus PaidStatus,
    DateTimeOffset CreatedAt,
    OrderFulfillment Fulfillment,
    long CashToCollect,
    bool ByCourier);

/// <summary>An order line: a dish, or (step 17) a set with its composition copy (each dish's count in one set).</summary>
/// <param name="Bonuses">Cook bonuses (2026-12-16): the line's copy, one per portion, in the cook's order.</param>
public sealed record SummaryLine(
    long MenuItemId, long? DishId, string Name, DishCategory? Category, int Qty, long? SetId, IReadOnlyList<SummaryComponent> Components,
    IReadOnlyList<SummaryBonus>? Bonuses = null)
{
    public bool IsSet => SetId is not null;
}

/// <summary>A bonus of an order line's copy: its catalog id (to add up and order) and the name the order holds.</summary>
public sealed record SummaryBonus(long BonusId, string Name);

/// <summary>A bonus to pack: its name and how many (the portions that get it).</summary>
public sealed record BonusCount(string Name, int Qty);

public sealed record SummaryComponent(long DishId, string Name, DishCategory Category, int Qty);

/// <summary>Where a dish's kitchen total comes from: a set (by name) or the dish ordered alone (<c>null</c>).</summary>
public sealed record KitchenSource(string? SetName, int Qty);

/// <summary>One dish to cook: sets' portions and the dish alone added up (by dish, not by menu row).</summary>
public sealed record KitchenLine(long DishId, string Name, DishCategory Category, int Qty, IReadOnlyList<KitchenSource> Sources);

/// <summary>A set sold: its menu row, name and count over the live orders.</summary>
public sealed record SoldSetLine(long MenuItemId, string Name, int Qty);

/// <summary>
/// One delivery stop: an address of the menu's orders, as its first order copied it (<c>orders.address_snapshot</c>).
/// <see cref="ContactName"/> and <see cref="ContactPhone"/>: the contact person at a shared address; the customer and
/// their phone (<c>users.phone</c>) at a personal one.
/// </summary>
public sealed record SummaryAddress(
    long Id, AddressKind Kind, string Name, double? Lat, double? Lng, string? AddressText, string? Entrance, string? Floor,
    string? Apartment, string? Landmark, string? Note, string? ContactName, string? ContactPhone)
{
    /// <summary>The stop's heading: a shared address by name, a personal one by the customer ("Aziza (Uy)").</summary>
    public string Title => Kind == AddressKind.Shared ? Name : $"{ContactName} ({Name})";
}

/// <summary>Everything the three lists are made of; the Mini App's "Xulosa" screen shows the same data.</summary>
public sealed record SummaryData(
    DailyMenu Menu,
    IReadOnlyList<SummaryOrder> Orders,
    IReadOnlyDictionary<long, SummaryAddress> Addresses)
{
    /// <summary>Final once the deadline closed the menu; before that a "current state" preview.</summary>
    public bool Final => Menu.Status is MenuStatus.Closed or MenuStatus.Delivered;

    public long Total => Orders.Sum(order => order.Total);

    /// <summary>
    /// Kitchen list: dish × portions over the live orders, in menu category order. Step 17: a set adds its count × each
    /// component's count to that dish; the sources say how much came from each set and how much alone.
    /// </summary>
    public IReadOnlyList<KitchenLine> Kitchen => Orders.SelectMany(order => order.Lines)
        .SelectMany(line => line.IsSet
            ? line.Components.Select(component => (component.DishId, component.Name, component.Category, Qty: line.Qty * component.Qty, SetName: (string?)line.Name))
            : [(line.DishId!.Value, line.Name, line.Category!.Value, line.Qty, SetName: (string?)null)])
        .GroupBy(part => part.Item1)
        .Select(group => new KitchenLine(
            group.Key,
            group.First().Name,
            group.First().Category,
            group.Sum(part => part.Item4),
            group.GroupBy(part => part.SetName)
                .Select(source => new KitchenSource(source.Key, source.Sum(part => part.Item4)))
                .OrderBy(source => source.SetName is null).ThenBy(source => source.SetName, StringComparer.Ordinal)
                .ToList()))
        .OrderBy(line => line.Category).ThenBy(line => line.Name, StringComparer.Ordinal)
        .ToList();

    /// <summary>Cook bonuses: every bonus × the portions that get it, over the live orders (from the copies), in catalog order.</summary>
    public IReadOnlyList<BonusCount> Bonuses => CountBonuses(Orders.SelectMany(order => order.Lines));

    /// <summary>The bonuses of some order lines: each bonus × the portions that get it, by the copy's name (SPEC §7), in catalog order.</summary>
    public static IReadOnlyList<BonusCount> CountBonuses(IEnumerable<SummaryLine> lines) => lines
        .SelectMany(line => (line.Bonuses ?? []).Select(bonus => (bonus.BonusId, bonus.Name, line.Qty)))
        .GroupBy(part => part.Name, StringComparer.Ordinal)
        .OrderBy(group => group.Min(part => part.BonusId))
        .Select(group => new BonusCount(group.Key, group.Sum(part => part.Qty)))
        .ToList();

    /// <summary>Sets sold over the live orders, by name (step 17).</summary>
    public IReadOnlyList<SoldSetLine> SoldSets => Orders.SelectMany(order => order.Lines).Where(line => line.IsSet)
        .GroupBy(line => (line.MenuItemId, line.Name))
        .Select(group => new SoldSetLine(group.Key.MenuItemId, group.Key.Name, group.Sum(line => line.Qty)))
        .OrderBy(line => line.Name, StringComparer.Ordinal)
        .ToList();

    /// <summary>The packing and delivery order: shared addresses by name, then personal ones by the customer's name.</summary>
    public IReadOnlyList<SummaryAddress> AddressesInOrder => Orders.Where(order => order.AddressId is not null).Select(order => order.AddressId!.Value).Distinct()
        .Select(id => Addresses[id])
        .OrderBy(address => address.Kind == AddressKind.Shared ? 0 : 1)
        .ThenBy(address => address.Kind == AddressKind.Shared ? address.Name : address.ContactName, StringComparer.Ordinal)
        .ThenBy(address => address.Name, StringComparer.Ordinal)
        .ThenBy(address => address.Id)
        .ToList();

    /// <summary>Pickup orders, by customer: the customers come for them.</summary>
    public IReadOnlyList<SummaryOrder> PickupOrders => Orders.Where(order => order.Fulfillment == OrderFulfillment.Pickup)
        .OrderBy(order => order.CustomerName, StringComparer.Ordinal).ThenBy(order => order.Id).ToList();

    /// <summary>Cash still to be collected at an address, taxi orders included (the cook collects theirs).</summary>
    public long CashFor(long addressId) => Orders.Where(order => order.AddressId == addressId).Sum(order => order.CashToCollect);

    /// <summary>The orders at an address a courier brings.</summary>
    public IEnumerable<SummaryOrder> CourierOrdersAt(long addressId) => Orders.Where(order => order.ByCourier && order.AddressId == addressId);

    /// <summary>The stops a courier can get: the addresses with an order that rides with one, in the delivery order.</summary>
    public IReadOnlyList<SummaryAddress> CourierStops => [.. AddressesInOrder.Where(address => CourierOrdersAt(address.Id).Any())];
}

/// <summary>
/// The deadline summary (SPEC "Oshpaz paneli" 6): kitchen list (dish × portions), packing list (address → customer →
/// dishes, comment; pickup orders last under "Olib ketish") and delivery list (stops in order from the orders' address copies: address fields, the
/// contact person or the customer with their phone, cash to collect).
/// Rendered as plain text in the cook's language, one message per list, each split to Telegram's 4096 characters.
/// Platform code: reads with the cook id explicit, so it works in a job, a webhook and a cook or customer request.
/// </summary>
public sealed class DeadlineSummary(PreppaDbContext db, BotTexts texts)
{
    public const int MaxMessage = 4096;

    private static readonly NumberFormatInfo Money = new() { NumberGroupSeparator = " ", NumberGroupSizes = [3] };

    private static readonly NumberFormatInfo EnglishMoney = new() { NumberGroupSeparator = ",", NumberGroupSizes = [3] };

    /// <summary>
    /// A bot text's amount in the text's language: "72 000" in Uzbek and Russian, "72,000" in English (owner, 2026-12-08;
    /// the English templates add "UZS").
    /// </summary>
    public static string Format(long amount, Language language) =>
        amount.ToString("#,0", language == Language.En ? EnglishMoney : Money);

    public static string Items(IEnumerable<SummaryLine> lines) =>
        string.Join(", ", lines.Select(line => string.Create(CultureInfo.InvariantCulture, $"{line.Name} × {line.Qty}")));

    public async Task<SummaryData> LoadAsync(long menuId, long cookId, CancellationToken cancellationToken)
    {
        var menu = await Rows(db.DailyMenus).SingleAsync(row => row.Id == menuId && row.CookId == cookId, cancellationToken);
        var orders = await Rows(db.Orders)
            .Where(order => order.MenuId == menuId && order.CookId == cookId && order.Status != OrderStatus.Cancelled)
            .Join(Rows(db.CookCustomers), order => order.CookCustomerId, customer => customer.Id, (order, customer) => new { order, customer.UserId })
            .Join(Rows(db.Users), row => row.UserId, user => user.Id, (row, user) => new { row.order, user.FirstName, user.Phone })
            .OrderBy(row => row.order.Id)
            .ToListAsync(cancellationToken);
        var orderIds = orders.Select(row => row.order.Id).ToList();
        // Left joins: a set row has no dish (step 17); an inner join would silently drop it.
        var lineRows = await (
                from item in Rows(db.OrderItems)
                where orderIds.Contains(item.OrderId) && item.CookId == cookId
                join menuItem in Rows(db.DailyMenuItems) on item.MenuItemId equals menuItem.Id
                join dish in Rows(db.Dishes) on menuItem.DishId equals (long?)dish.Id into dishMatch
                from dish in dishMatch.DefaultIfEmpty()
                join set in Rows(db.DishSets) on menuItem.SetId equals (long?)set.Id into setMatch
                from set in setMatch.DefaultIfEmpty()
                select new
                {
                    item.Id,
                    item.OrderId,
                    item.MenuItemId,
                    menuItem.DishId,
                    menuItem.SetId,
                    Name = dish != null ? dish.Name : set!.Name,
                    Category = dish != null ? (DishCategory?)dish.Category : null,
                    item.Qty,
                })
            .ToListAsync(cancellationToken);
        var setRowIds = lineRows.Where(row => row.SetId != null).Select(row => row.MenuItemId).Distinct().ToList();
        var components = (await Rows(db.DailyMenuSetItems)
                .Where(component => setRowIds.Contains(component.MenuItemId) && component.CookId == cookId)
                .Join(Rows(db.Dishes), component => component.DishId, dish => dish.Id,
                    (component, dish) => new { ComponentId = component.Id, component.MenuItemId, DishId = dish.Id, dish.Name, dish.Category, component.Qty })
                .OrderBy(row => row.ComponentId)
                .ToListAsync(cancellationToken))
            .ToLookup(row => row.MenuItemId, row => new SummaryComponent(row.DishId, row.Name, row.Category, row.Qty));
        var lineIds = lineRows.Select(row => row.Id).ToList();
        var bonuses = (await Rows(db.OrderItemBonuses)
                .Where(copy => lineIds.Contains(copy.OrderItemId) && copy.CookId == cookId)
                .OrderBy(copy => copy.OrderItemId).ThenBy(copy => copy.Position)
                .Select(copy => new { copy.OrderItemId, copy.BonusItemId, copy.Name })
                .ToListAsync(cancellationToken))
            .ToLookup(copy => copy.OrderItemId, copy => new SummaryBonus(copy.BonusItemId, copy.Name));
        var lines = lineRows
            .OrderBy(row => row.SetId == null).ThenBy(row => row.MenuItemId)
            .ToLookup(row => row.OrderId, row => new SummaryLine(
                row.MenuItemId, row.DishId, row.Name, row.Category, row.Qty, row.SetId, [.. components[row.MenuItemId]], [.. bonuses[row.Id]]));
        // Each stop from its first order's copy: an address edited later does not change placed orders (SPEC Q4).
        var addresses = orders.Where(row => row.order.AddressId is not null).GroupBy(row => row.order.AddressId!.Value).ToDictionary(
            group => group.Key,
            group =>
            {
                var first = group.First();
                var copy = AddressSnapshot.Parse(first.order.AddressSnapshot);
                var shared = copy.Kind == AddressKind.Shared;
                return new SummaryAddress(
                    group.Key, copy.Kind, copy.Name, copy.Lat, copy.Lng, copy.AddressText, copy.Entrance, copy.Floor, copy.Apartment,
                    copy.Landmark, copy.Note, shared ? copy.ContactName : first.FirstName, shared ? copy.ContactPhone : first.Phone);
            });
        var paid = await PaidAsync(menu, orderIds, cancellationToken);

        return new SummaryData(
            menu,
            orders.Select(row => new SummaryOrder(
                row.order.Id, row.order.AddressId, row.FirstName, [.. lines[row.order.Id]], row.order.Comment,
                row.order.Total, row.order.PaymentMethod, row.order.PaidStatus, row.order.CreatedAt, row.order.Fulfillment,
                OrderDue.CashToCollect(row.order, paid.GetValueOrDefault(row.order.Id)), CourierLinkRules.GoesByCourier(row.order))).ToList(),
            addresses);
    }

    /// <summary>
    /// What was paid on each order: from the ledger once the menu closed. Before the close nothing is written there yet; a card
    /// receipt the cook confirmed is what the close will write (step 16).
    /// </summary>
    private Task<Dictionary<long, long>> PaidAsync(DailyMenu menu, List<long> orderIds, CancellationToken cancellationToken) =>
        menu.Status is MenuStatus.Closed or MenuStatus.Delivered
            ? OrderLedger.PaidByOrderAsync(Rows(db.LedgerEntries).Where(entry => entry.CookId == menu.CookId), orderIds, cancellationToken)
            : Rows(db.PaymentReceipts)
                .Where(receipt => orderIds.Contains(receipt.OrderId) && receipt.CookId == menu.CookId && receipt.Status == ReceiptStatus.Confirmed)
                .ToDictionaryAsync(receipt => receipt.OrderId, receipt => receipt.ConfirmedAmount ?? 0, cancellationToken);

    /// <summary>The summary as messages: title and kitchen, packing, delivery.</summary>
    public async Task<IReadOnlyList<string>> RenderAsync(long menuId, long cookId, Language language, CancellationToken cancellationToken)
    {
        var data = await LoadAsync(menuId, cookId, cancellationToken);
        var t = await texts.GetAllAsync("cook.summary.", language, cookId, cancellationToken);
        var date = data.Menu.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

        var head = new StringBuilder()
            .AppendLine(Text(t, data.Final ? "cook.summary.title" : "cook.summary.title_current", ("date", date)))
            .Append(Text(t, "cook.summary.totals", ("orders", Count(data.Orders.Count)), ("total", Format(data.Total, language))));
        if (data.Orders.Count == 0)
        {
            head.AppendLine().AppendLine().Append(Text(t, "cook.summary.empty"));
            return Split(head.ToString());
        }

        head.AppendLine().AppendLine().AppendLine(Text(t, "cook.summary.kitchen"));
        head.Append(KitchenText(t, data));

        var taxi = await texts.GetAsync("cook.order.taxi", language, cookId, cancellationToken);
        var packing = new StringBuilder(Text(t, "cook.summary.packing"));
        foreach (var address in data.AddressesInOrder)
        {
            packing.AppendLine().AppendLine().Append(address.Title);
            foreach (var order in data.Orders.Where(order => order.AddressId == address.Id).OrderBy(order => order.CustomerName, StringComparer.Ordinal))
            {
                packing.AppendLine().Append("• ").Append(order.CustomerName).Append(": ").Append(PackingItems(t, order.Lines));
                if (order.Comment is { } comment)
                {
                    packing.Append("; ").Append(Text(t, "cook.summary.comment", ("comment", comment)));
                }

                if (order.Fulfillment == OrderFulfillment.Taxi)
                {
                    packing.Append(" (").Append(taxi).Append(')');
                }

                AppendOrderBonuses(packing, order);
            }
        }

        if (data.PickupOrders.Count > 0)
        {
            packing.AppendLine().AppendLine().Append(Text(t, "cook.summary.pickup_title"));
            foreach (var order in data.PickupOrders)
            {
                packing.AppendLine().Append("• ").Append(order.CustomerName).Append(": ").Append(PackingItems(t, order.Lines));
                if (order.Comment is { } comment)
                {
                    packing.Append("; ").Append(Text(t, "cook.summary.comment", ("comment", comment)));
                }

                AppendOrderBonuses(packing, order);
            }
        }

        var delivery = new StringBuilder(Text(t, "cook.summary.delivery"));
        var number = 0;
        foreach (var address in data.AddressesInOrder)
        {
            var orders = data.Orders.Count(order => order.AddressId == address.Id);
            delivery.AppendLine().AppendLine()
                .Append(Count(++number)).Append(". ")
                .Append(Text(t, "cook.summary.stop", ("address", address.Title), ("orders", Count(orders))));
            if (data.Orders.Any(order => order.AddressId == address.Id && order.Fulfillment == OrderFulfillment.Taxi))
            {
                delivery.Append(" (").Append(taxi).Append(')');
            }
            var place = Place(t, address);
            if (place.Length > 0)
            {
                delivery.AppendLine().Append(Text(t, "cook.summary.address", ("address", place)));
            }

            var contact = string.Join(" ", new[] { address.ContactName, address.ContactPhone }.Where(part => !string.IsNullOrWhiteSpace(part)));
            if (contact.Length > 0)
            {
                var key = address.Kind == AddressKind.Shared ? "cook.summary.contact" : "cook.summary.customer";
                delivery.AppendLine().Append(Text(t, key, ("contact", contact)));
            }

            var cash = data.CashFor(address.Id);
            if (cash > 0)
            {
                delivery.AppendLine().Append(Text(t, "cook.summary.cash", ("amount", Format(cash, language))));
            }
        }

        return [.. Split(head.ToString()), .. Split(packing.ToString()), .. Split(delivery.ToString())];
    }

    /// <summary>
    /// The kitchen list as lines ("Plov × 2"), as before when nothing is a set. With sets (step 17): "Sotilgan setlar"
    /// (set × count), then "Pishirish uchun jami" with each dish's sources when a set is among them
    /// ("Plov × 9 (Tushlik set: 5 · alohida: 4)"). <paramref name="t"/> holds the <c>cook.summary.*</c> texts.
    /// </summary>
    public static string KitchenText(IReadOnlyDictionary<string, string> t, SummaryData data)
    {
        var text = DishesText(t, data);
        var bonuses = data.Bonuses;
        return bonuses.Count == 0 ? text : text + "\n\n" + Text(t, "cook.summary.bonuses", ("bonuses", BonusText(bonuses)));
    }

    /// <summary>"Non × 9, Salat × 9": bonuses to pack.</summary>
    public static string BonusText(IEnumerable<BonusCount> bonuses) =>
        string.Join(", ", bonuses.Select(bonus => string.Create(CultureInfo.InvariantCulture, $"{bonus.Name} × {bonus.Qty}")));

    /// <summary>"  + Non × 2, Salat × 2" under an order on the packing list, when its lines carry bonuses.</summary>
    private static void AppendOrderBonuses(StringBuilder packing, SummaryOrder order)
    {
        var bonuses = SummaryData.CountBonuses(order.Lines);
        if (bonuses.Count > 0)
        {
            packing.AppendLine().Append("  + ").Append(BonusText(bonuses));
        }
    }

    private static string DishesText(IReadOnlyDictionary<string, string> t, SummaryData data)
    {
        var dishes = data.Kitchen.Select(line => line.Sources.Any(source => source.SetName is not null)
            ? string.Create(CultureInfo.InvariantCulture, $"{line.Name} × {line.Qty} ({string.Join(" · ", line.Sources.Select(source => Source(t, source)))})")
            : string.Create(CultureInfo.InvariantCulture, $"{line.Name} × {line.Qty}"));
        if (data.SoldSets.Count == 0)
        {
            return string.Join('\n', dishes);
        }

        return new StringBuilder()
            .AppendLine(Text(t, "cook.summary.sets"))
            .AppendJoin('\n', data.SoldSets.Select(line => string.Create(CultureInfo.InvariantCulture, $"{line.Name} × {line.Qty}")))
            .AppendLine().AppendLine()
            .AppendLine(Text(t, "cook.summary.kitchen_total"))
            .AppendJoin('\n', dishes)
            .ToString();
    }

    /// <summary>A packing line per order line; a set carries its composition ("Tushlik set × 1 (tarkibi: Plov, Non × 2)").</summary>
    public static string PackingItems(IReadOnlyDictionary<string, string> t, IEnumerable<SummaryLine> lines) =>
        string.Join(", ", lines.Select(line => line.IsSet
            ? string.Create(CultureInfo.InvariantCulture, $"{line.Name} × {line.Qty} ({Text(t, "cook.summary.set_line", ("items", Components(line.Components)))})")
            : string.Create(CultureInfo.InvariantCulture, $"{line.Name} × {line.Qty}")));

    /// <summary>"Plov, Non × 2": one set's dishes, a count only above one.</summary>
    public static string Components(IEnumerable<SummaryComponent> components) =>
        string.Join(", ", components.Select(component => component.Qty == 1
            ? component.Name
            : string.Create(CultureInfo.InvariantCulture, $"{component.Name} × {component.Qty}")));

    private static string Source(IReadOnlyDictionary<string, string> t, KitchenSource source) => source.SetName is { } name
        ? string.Create(CultureInfo.InvariantCulture, $"{name}: {source.Qty}")
        : Text(t, "cook.summary.alone", ("qty", Count(source.Qty)));

    /// <summary>Cuts a text into messages of at most <see cref="MaxMessage"/> characters, at line ends where it can.</summary>
    public static IReadOnlyList<string> Split(string text)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        foreach (var line in text.Split('\n'))
        {
            var piece = line;
            while (piece.Length > MaxMessage)
            {
                Flush();
                parts.Add(piece[..MaxMessage]);
                piece = piece[MaxMessage..];
            }

            if (current.Length > 0 && current.Length + 1 + piece.Length > MaxMessage)
            {
                Flush();
            }

            if (current.Length > 0)
            {
                current.Append('\n');
            }

            current.Append(piece);
        }

        Flush();
        return parts;

        void Flush()
        {
            if (current.Length > 0)
            {
                parts.Add(current.ToString().TrimEnd('\n'));
                current.Clear();
            }
        }
    }

    /// <summary>
    /// "Chilonzor 9, kirish 2, 4-qavat, xonadon 12, mo'ljal: Korzinka, Domofon 12": the parts that are set. Entrance, floor
    /// and apartment get their label only as a bare number, like the Mini App (<see cref="AddressDetailFormat"/>: "3-qavat"
    /// stays "3-qavat"); the landmark is free text and always keeps its label.
    /// </summary>
    private static string Place(IReadOnlyDictionary<string, string> t, SummaryAddress address)
    {
        static string? Detail(IReadOnlyDictionary<string, string> t, string key, string? value) =>
            AddressDetailFormat.Format(value, t.GetValueOrDefault(key, key));

        return string.Join(", ", new[]
        {
            address.AddressText,
            Detail(t, "cook.summary.entrance", address.Entrance),
            Detail(t, "cook.summary.floor", address.Floor),
            Detail(t, "cook.summary.apartment", address.Apartment),
            string.IsNullOrWhiteSpace(address.Landmark) ? null : Text(t, "cook.summary.landmark", ("value", address.Landmark)),
            address.Note,
        }.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    private static string Count(int count) => count.ToString(CultureInfo.InvariantCulture);

    private static string Text(IReadOnlyDictionary<string, string> texts, string key, params (string Name, string Value)[] values) =>
        BotTexts.Fill(texts.GetValueOrDefault(key, key), values);

    private static IQueryable<T> Rows<T>(DbSet<T> set)
        where T : class => set.IgnoreQueryFilters([TenantFilter.Name, CustomerFilter.Name]).AsNoTracking();
}
