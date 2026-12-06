using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Telegram;
using Oshpazim.Domain;
using Oshpazim.Domain.Addresses;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Deadlines;

/// <summary>One live order as the summary lists it.</summary>
public sealed record SummaryOrder(
    long Id,
    long AddressId,
    string CustomerName,
    IReadOnlyList<SummaryLine> Lines,
    string? Comment,
    IReadOnlyList<string> Gifts,
    long Total,
    OrderPaymentMethod PaymentMethod,
    PaidStatus PaidStatus,
    DateTimeOffset CreatedAt);

public sealed record SummaryLine(long MenuItemId, string Name, DishCategory Category, int Qty);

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

    /// <summary>Kitchen list: dish × portions over the live orders, in menu category order.</summary>
    public IReadOnlyList<SummaryLine> Kitchen => Orders.SelectMany(order => order.Lines)
        .GroupBy(line => (line.MenuItemId, line.Name, line.Category))
        .Select(group => new SummaryLine(group.Key.MenuItemId, group.Key.Name, group.Key.Category, group.Sum(line => line.Qty)))
        .OrderBy(line => line.Category).ThenBy(line => line.Name, StringComparer.Ordinal)
        .ToList();

    /// <summary>The packing and delivery order: shared addresses by name, then personal ones by the customer's name.</summary>
    public IReadOnlyList<SummaryAddress> AddressesInOrder => Orders.Select(order => order.AddressId).Distinct()
        .Select(id => Addresses[id])
        .OrderBy(address => address.Kind == AddressKind.Shared ? 0 : 1)
        .ThenBy(address => address.Kind == AddressKind.Shared ? address.Name : address.ContactName, StringComparer.Ordinal)
        .ThenBy(address => address.Name, StringComparer.Ordinal)
        .ThenBy(address => address.Id)
        .ToList();

    /// <summary>Cash the courier collects at an address: unpaid cash orders.</summary>
    public long CashFor(long addressId) => Orders
        .Where(order => order.AddressId == addressId && order.PaymentMethod == OrderPaymentMethod.Cash && order.PaidStatus == PaidStatus.Unpaid)
        .Sum(order => order.Total);
}

/// <summary>
/// The deadline summary (SPEC "Oshpaz paneli" 6): kitchen list (dish × portions), packing list (address → customer →
/// dishes, comment and gift) and delivery list (stops in order from the orders' address copies: address fields, the
/// contact person or the customer with their phone, cash to collect).
/// Rendered as plain text in the cook's language, one message per list, each split to Telegram's 4096 characters.
/// Platform code: reads with the cook id explicit, so it works in a job, a webhook and a cook or customer request.
/// </summary>
public sealed class DeadlineSummary(OshpazimDbContext db, BotTexts texts)
{
    public const int MaxMessage = 4096;

    private static readonly NumberFormatInfo Money = new() { NumberGroupSeparator = " ", NumberGroupSizes = [3] };

    public static string Format(long amount) => amount.ToString("#,0", Money);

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
        var lines = (await Rows(db.OrderItems)
                .Where(item => orderIds.Contains(item.OrderId) && item.CookId == cookId)
                .Join(Rows(db.DailyMenuItems), item => item.MenuItemId, menuItem => menuItem.Id, (item, menuItem) => new { item, menuItem.DishId })
                .Join(Rows(db.Dishes), row => row.DishId, dish => dish.Id, (row, dish) => new { row.item.OrderId, row.item.MenuItemId, dish.Name, dish.Category, row.item.Qty })
                .OrderBy(row => row.MenuItemId)
                .ToListAsync(cancellationToken))
            .ToLookup(row => row.OrderId, row => new SummaryLine(row.MenuItemId, row.Name, row.Category, row.Qty));
        var gifts = (await Rows(db.BonusApplications)
                .Where(application => application.MenuId == menuId && application.CookId == cookId && application.OrderId != null)
                .Join(Rows(db.BonusRules).Where(rule => rule.Type == BonusType.Gift), application => application.RuleId, rule => rule.Id,
                    (application, rule) => new { OrderId = application.OrderId!.Value, rule.Value })
                .ToListAsync(cancellationToken))
            .ToLookup(row => row.OrderId, row => BonusRuleValue.Read(row.Value).GiftText ?? "");

        // Each stop from its first order's copy: an address edited later does not change placed orders (SPEC Q4).
        var addresses = orders.GroupBy(row => row.order.AddressId).ToDictionary(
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

        return new SummaryData(
            menu,
            orders.Select(row => new SummaryOrder(
                row.order.Id, row.order.AddressId, row.FirstName, [.. lines[row.order.Id]], row.order.Comment, [.. gifts[row.order.Id]],
                row.order.Total, row.order.PaymentMethod, row.order.PaidStatus, row.order.CreatedAt)).ToList(),
            addresses);
    }

    /// <summary>The summary as messages: title and kitchen, packing, delivery.</summary>
    public async Task<IReadOnlyList<string>> RenderAsync(long menuId, long cookId, Language language, CancellationToken cancellationToken)
    {
        var data = await LoadAsync(menuId, cookId, cancellationToken);
        var t = await texts.GetAllAsync("cook.summary.", language, cookId, cancellationToken);
        var date = data.Menu.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

        var head = new StringBuilder()
            .AppendLine(Text(t, data.Final ? "cook.summary.title" : "cook.summary.title_current", ("date", date)))
            .Append(Text(t, "cook.summary.totals", ("orders", Count(data.Orders.Count)), ("total", Format(data.Total))));
        if (data.Orders.Count == 0)
        {
            head.AppendLine().AppendLine().Append(Text(t, "cook.summary.empty"));
            return Split(head.ToString());
        }

        head.AppendLine().AppendLine().AppendLine(Text(t, "cook.summary.kitchen"));
        head.AppendJoin('\n', data.Kitchen.Select(line => string.Create(CultureInfo.InvariantCulture, $"{line.Name} × {line.Qty}")));

        var packing = new StringBuilder(Text(t, "cook.summary.packing"));
        foreach (var address in data.AddressesInOrder)
        {
            packing.AppendLine().AppendLine().Append(address.Title);
            foreach (var order in data.Orders.Where(order => order.AddressId == address.Id).OrderBy(order => order.CustomerName, StringComparer.Ordinal))
            {
                packing.AppendLine().Append("• ").Append(order.CustomerName).Append(": ").Append(Items(order.Lines));
                if (order.Comment is { } comment)
                {
                    packing.Append("; ").Append(Text(t, "cook.summary.comment", ("comment", comment)));
                }

                foreach (var gift in order.Gifts)
                {
                    packing.Append("; ").Append(Text(t, "cook.summary.gift", ("gift", gift)));
                }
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
                delivery.AppendLine().Append(Text(t, "cook.summary.cash", ("amount", Format(cash))));
            }
        }

        return [.. Split(head.ToString()), .. Split(packing.ToString()), .. Split(delivery.ToString())];
    }

    /// <summary>The kitchen list alone (dish × portions), as lines: the "qo'shimcha buyurtma" note repeats it.</summary>
    public async Task<string> KitchenAsync(long menuId, long cookId, CancellationToken cancellationToken) =>
        string.Join('\n', (await LoadAsync(menuId, cookId, cancellationToken)).Kitchen
            .Select(line => string.Create(CultureInfo.InvariantCulture, $"{line.Name} × {line.Qty}")));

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
