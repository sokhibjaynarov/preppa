using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Outbox;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain;
using Preppa.Domain.Analytics;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Deadlines;

/// <summary>
/// Everything the cook hears about the day's orders: the deadline summary, a late order, a new order (when the cook
/// asked for each one), the status 30 minutes before the deadline, and the replies to <c>/today</c> and
/// <c>/summary</c>. Sent through <see cref="CookMessenger"/>: from the cook's own bot once the cook pressed Start there,
/// else from the platform bot (owner, 2026-12-07). Each is queued in the caller's transaction (<see cref="BotOutbox"/>).
/// </summary>
public sealed class CookNotifications(
    PreppaDbContext db, DeadlineSummary summary, CookMessenger messenger, BotTexts texts, TimeProvider time)
{
    /// <summary>
    /// The final summary, in the close transaction. Each message carries the owner alert "Deadline xulosasi
    /// yuborilmadi", queued if Telegram never takes it; a <c>summary_sent</c> event records it.
    /// </summary>
    public async Task SummaryAsync(long menuId, long cookId, CancellationToken cancellationToken)
    {
        if (await messenger.ChatAsync(cookId, cancellationToken) is not { } owner)
        {
            return;
        }

        var date = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.Id == menuId && menu.CookId == cookId).Select(menu => menu.Date).SingleAsync(cancellationToken);
        var failureAlert = new OutboxFailureAlert(
            "owner.summary_failed",
            $"summary:{menuId}",
            new Dictionary<string, string> { ["cook"] = owner.CookName, ["date"] = Date(date) });
        await messenger.SendAsync(
            owner, await summary.RenderAsync(menuId, cookId, owner.Language, cancellationToken), cancellationToken, failureAlert: failureAlert);

        db.Events.Add(new AnalyticsEvent
        {
            CookId = cookId,
            Type = EventType.SummarySent,
            Payload = new JsonObject { ["menu_id"] = menuId }.ToJsonString(),
        });
    }

    /// <summary>"Qo'shimcha buyurtma": who, which address, what, and the kitchen total now (not the whole summary again).</summary>
    public async Task LateOrderAsync(Order order, CancellationToken cancellationToken)
    {
        if (await messenger.ChatAsync(order.CookId, cancellationToken) is not { } owner)
        {
            return;
        }

        var data = await summary.LoadAsync(order.MenuId, order.CookId, cancellationToken);
        var placed = data.Orders.Single(row => row.Id == order.Id);
        var text = await texts.GetAsync(
            "cook.late_order",
            owner.Language,
            order.CookId,
            cancellationToken,
            ("date", Date(data.Menu.Date)),
            ("name", placed.CustomerName),
            ("address", await WhereAsync(data, placed, owner.Language, cancellationToken)),
            ("items", DeadlineSummary.Items(placed.Lines)),
            ("total", DeadlineSummary.Format(order.Total, owner.Language)),
            ("kitchen", DeadlineSummary.KitchenText(await texts.GetAllAsync("cook.summary.", owner.Language, order.CookId, cancellationToken), data)));

        // Cook bonuses: this order's own bonuses right under its first line (the kitchen total lists everyone's).
        if (await BonusLineAsync(placed, owner.Language, order.CookId, cancellationToken) is { } bonuses)
        {
            var end = text.IndexOf('\n', StringComparison.Ordinal);
            text = end < 0 ? text + "\n" + bonuses : text[..end] + "\n" + bonuses + text[end..];
        }

        await messenger.SendAsync(owner, text, cancellationToken);
    }

    /// <summary>Where the order goes: its stop ("IT Park", "Aziza (Uy) (taksi)"), or "olib ketadi" for pickup (19-qadam).</summary>
    private async Task<string> WhereAsync(SummaryData data, SummaryOrder order, Language language, CancellationToken cancellationToken)
    {
        var cookId = data.Menu.CookId;
        if (order.AddressId is not long addressId)
        {
            return await texts.GetAsync("cook.order.pickup", language, cookId, cancellationToken);
        }

        var title = data.Addresses[addressId].Title;
        return order.Fulfillment == OrderFulfillment.Taxi
            ? $"{title} ({await texts.GetAsync("cook.order.taxi", language, cookId, cancellationToken)})"
            : title;
    }

    /// <summary>"Bonuslar: Non × 2, Salat × 2." for an order whose lines carry bonuses (cook bonuses, 2026-12-16); else null.</summary>
    private async Task<string?> BonusLineAsync(SummaryOrder order, Language language, long cookId, CancellationToken cancellationToken)
    {
        var bonuses = SummaryData.CountBonuses(order.Lines);
        return bonuses.Count == 0
            ? null
            : await texts.GetAsync("cook.order.bonuses", language, cookId, cancellationToken, ("bonuses", DeadlineSummary.BonusText(bonuses)));
    }

    /// <summary>A new customer order, when the cook asked to hear about each one (<c>cooks.notify_each_order</c>).</summary>
    public async Task NewOrderAsync(Order order, CancellationToken cancellationToken)
    {
        var wanted = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => cook.Id == order.CookId).Select(cook => cook.NotifyEachOrder).SingleAsync(cancellationToken);
        if (!wanted || await messenger.ChatAsync(order.CookId, cancellationToken) is not { } owner)
        {
            return;
        }

        var data = await summary.LoadAsync(order.MenuId, order.CookId, cancellationToken);
        var placed = data.Orders.Single(row => row.Id == order.Id);
        var text = await texts.GetAsync(
            "cook.new_order",
            owner.Language,
            order.CookId,
            cancellationToken,
            ("name", placed.CustomerName),
            ("address", await WhereAsync(data, placed, owner.Language, cancellationToken)),
            ("items", DeadlineSummary.Items(placed.Lines)),
            ("total", DeadlineSummary.Format(order.Total, owner.Language)));

        // Customers order for later days too: the message names a day other than today, so it is not taken for today's order.
        if (data.Menu.Date != TashkentTime.Today(time.GetUtcNow()))
        {
            text += $" ({Date(data.Menu.Date)})";
        }

        if (await BonusLineAsync(placed, owner.Language, order.CookId, cancellationToken) is { } bonuses)
        {
            text += "\n" + bonuses;
        }

        await messenger.SendAsync(owner, text, cancellationToken);
    }

    /// <summary>30 minutes before the deadline: orders so far, per address.</summary>
    public async Task DeadlineSoonAsync(long menuId, long cookId, CancellationToken cancellationToken)
    {
        if (await messenger.ChatAsync(cookId, cancellationToken) is not { } owner)
        {
            return;
        }

        var data = await summary.LoadAsync(menuId, cookId, cancellationToken);
        var text = new StringBuilder(await texts.GetAsync(
            "cook.deadline_soon",
            owner.Language,
            cookId,
            cancellationToken,
            ("time", Time(data.Menu.DeadlineAt)),
            ("orders", data.Orders.Count.ToString(CultureInfo.InvariantCulture)),
            ("total", DeadlineSummary.Format(data.Total, owner.Language))));
        await AppendAddressesAsync(text, data, owner.Language, cookId, cancellationToken);
        await messenger.SendAsync(owner, text.ToString(), cancellationToken, expiresAt: data.Menu.DeadlineAt);
    }

    /// <summary>
    /// <c>/today</c>: today's menu (Asia/Tashkent) in short — its state, orders and total, per address — then the other
    /// days still taking orders (a later day's published menu, an earlier one extended past midnight).
    /// </summary>
    public async Task TodayAsync(long cookId, CookChat owner, CancellationToken cancellationToken)
    {
        var otherDays = await OtherOpenDaysAsync(cookId, owner.Language, cancellationToken);
        if (await TodayMenuAsync(cookId, cancellationToken) is not { } menu)
        {
            await messenger.SendAsync(owner, await NoMenuTodayAsync(cookId, owner.Language, otherDays, cancellationToken), cancellationToken);
            return;
        }

        var data = await summary.LoadAsync(menu.Id, cookId, cancellationToken);
        var t = await texts.GetAllAsync("cook.today", owner.Language, cookId, cancellationToken);
        var text = new StringBuilder(DayLine(t, owner.Language, menu, data.Orders.Count, data.Total));
        await AppendAddressesAsync(text, data, owner.Language, cookId, cancellationToken);
        if (otherDays is not null)
        {
            text.AppendLine().AppendLine().Append(otherDays);
        }

        await messenger.SendAsync(owner, text.ToString(), cancellationToken);
    }

    /// <summary>
    /// <c>/summary</c>: the summary of today's menu now — final after the deadline, else the current state — then the other
    /// days still taking orders in a message of their own.
    /// </summary>
    public async Task CurrentSummaryAsync(long cookId, CookChat owner, CancellationToken cancellationToken)
    {
        var otherDays = await OtherOpenDaysAsync(cookId, owner.Language, cancellationToken);
        if (await TodayMenuAsync(cookId, cancellationToken) is not { Status: MenuStatus.Open or MenuStatus.Closed or MenuStatus.Delivered } menu)
        {
            await messenger.SendAsync(owner, await NoMenuTodayAsync(cookId, owner.Language, otherDays, cancellationToken), cancellationToken);
            return;
        }

        await messenger.SendAsync(owner, await summary.RenderAsync(menu.Id, cookId, owner.Language, cancellationToken), cancellationToken);
        if (otherDays is not null)
        {
            await messenger.SendAsync(owner, otherDays, cancellationToken);
        }
    }

    private async Task<string> NoMenuTodayAsync(long cookId, Language language, string? otherDays, CancellationToken cancellationToken)
    {
        var text = await texts.GetAsync("cook.no_menu_today", language, cookId, cancellationToken);
        return otherDays is null ? text : $"{text}\n\n{otherDays}";
    }

    /// <summary>"10.12.2026: qabul ochiq, 11:00 gacha. Buyurtmalar: 2 ta, jami 70 000 so'm." (<c>cook.today</c>).</summary>
    /// <param name="t">The <c>cook.today</c> texts (<see cref="BotTexts.GetAllAsync"/>): one query for any number of lines.</param>
    private static string DayLine(IReadOnlyDictionary<string, string> t, Language language, DailyMenu menu, int orders, long total)
    {
        var state = Text(
            t,
            "cook.today.state." + menu.Status.ToString().ToLowerInvariant(),
            ("time", Time(menu.Status == MenuStatus.Scheduled && menu.PublishAt is { } publishAt ? publishAt : menu.DeadlineAt)));
        return Text(
            t,
            "cook.today",
            ("date", Date(menu.Date)),
            ("state", state),
            ("orders", orders.ToString(CultureInfo.InvariantCulture)),
            ("total", DeadlineSummary.Format(total, language)));
    }

    private static string Text(IReadOnlyDictionary<string, string> t, string key, params (string Name, string Value)[] values) =>
        BotTexts.Fill(t.GetValueOrDefault(key, key), values);

    /// <summary>
    /// "Qabul ochiq boshqa kunlar:" and a line per open menu of another day (by date), or null when there is none. Two
    /// queries whatever the number of days: the menus, then their live orders grouped.
    /// </summary>
    private async Task<string?> OtherOpenDaysAsync(long cookId, Language language, CancellationToken cancellationToken)
    {
        var today = TashkentTime.Today(time.GetUtcNow());
        var menus = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(menu => menu.CookId == cookId && menu.Date != today && menu.Status == MenuStatus.Open)
            .OrderBy(menu => menu.Date).ThenBy(menu => menu.Id)
            .Take(OtherDaysLimit)
            .ToListAsync(cancellationToken);
        if (menus.Count == 0)
        {
            return null;
        }

        var ids = menus.Select(menu => menu.Id).ToList();
        var orders = await db.Orders.IgnoreQueryFilters([TenantFilter.Name, CustomerFilter.Name]).AsNoTracking()
            .Where(order => order.CookId == cookId && ids.Contains(order.MenuId) && order.Status != OrderStatus.Cancelled)
            .GroupBy(order => order.MenuId)
            .Select(group => new { MenuId = group.Key, Orders = group.Count(), Total = group.Sum(order => order.Total) })
            .ToDictionaryAsync(row => row.MenuId, cancellationToken);

        var t = await texts.GetAllAsync("cook.today", language, cookId, cancellationToken);
        var text = new StringBuilder(await texts.GetAsync("cook.other_open_days", language, cookId, cancellationToken));
        foreach (var menu in menus)
        {
            var sum = orders.GetValueOrDefault(menu.Id);
            text.AppendLine().Append(DayLine(t, language, menu, sum?.Orders ?? 0, sum?.Total ?? 0));
        }

        return text.ToString();
    }

    /// <summary>At most this many other days are listed (a cook publishes a week ahead at most).</summary>
    private const int OtherDaysLimit = 14;

    private async Task AppendAddressesAsync(StringBuilder text, SummaryData data, Language language, long cookId, CancellationToken cancellationToken)
    {
        foreach (var address in data.AddressesInOrder)
        {
            text.AppendLine().Append(await texts.GetAsync(
                "cook.summary.stop",
                language,
                cookId,
                cancellationToken,
                ("address", address.Title),
                ("orders", data.Orders.Count(order => order.AddressId == address.Id).ToString(CultureInfo.InvariantCulture))));
        }
    }

    private Task<DailyMenu?> TodayMenuAsync(long cookId, CancellationToken cancellationToken)
    {
        var today = TashkentTime.Today(time.GetUtcNow());
        return db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .FirstOrDefaultAsync(menu => menu.CookId == cookId && menu.Date == today && menu.Status != MenuStatus.Cancelled, cancellationToken);
    }

    public static string Date(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static string Time(DateTimeOffset instant) =>
        TashkentTime.TimeOfDay(instant).ToString("HH:mm", CultureInfo.InvariantCulture);
}
