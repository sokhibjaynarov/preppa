using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.Outbox;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Domain;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Deadlines;

/// <summary>
/// Everything the cook hears about the day's orders: the deadline summary, a late order, a new order (when the cook
/// asked for each one), the status 30 minutes before the deadline, and the replies to <c>/today</c> and
/// <c>/summary</c>. Sent through <see cref="CookMessenger"/>: from the cook's own bot once the cook pressed Start there,
/// else from the platform bot (owner, 2026-12-07). Each is queued in the caller's transaction (<see cref="BotOutbox"/>).
/// </summary>
public sealed class CookNotifications(
    OshpazimDbContext db, DeadlineSummary summary, CookMessenger messenger, BotTexts texts, TimeProvider time)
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
            ("address", data.Addresses[order.AddressId].Title),
            ("items", DeadlineSummary.Items(placed.Lines)),
            ("total", DeadlineSummary.Format(order.Total, owner.Language)),
            ("kitchen", DeadlineSummary.KitchenText(await texts.GetAllAsync("cook.summary.", owner.Language, order.CookId, cancellationToken), data)));
        await messenger.SendAsync(owner, text, cancellationToken);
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
        await messenger.SendAsync(owner, await texts.GetAsync(
            "cook.new_order",
            owner.Language,
            order.CookId,
            cancellationToken,
            ("name", placed.CustomerName),
            ("address", data.Addresses[order.AddressId].Title),
            ("items", DeadlineSummary.Items(placed.Lines)),
            ("total", DeadlineSummary.Format(order.Total, owner.Language))), cancellationToken);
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
        await messenger.SendAsync(owner, text.ToString(), cancellationToken);
    }

    /// <summary><c>/today</c>: today's menu (Asia/Tashkent) in short — its state, orders and total, per address.</summary>
    public async Task TodayAsync(long cookId, CookChat owner, CancellationToken cancellationToken)
    {
        if (await TodayMenuAsync(cookId, cancellationToken) is not { } menu)
        {
            await messenger.SendAsync(owner, await texts.GetAsync("cook.no_menu_today", owner.Language, cookId, cancellationToken), cancellationToken);
            return;
        }

        var data = await summary.LoadAsync(menu.Id, cookId, cancellationToken);
        var state = await texts.GetAsync(
            "cook.today.state." + menu.Status.ToString().ToLowerInvariant(),
            owner.Language,
            cookId,
            cancellationToken,
            ("time", Time(menu.Status == MenuStatus.Scheduled && menu.PublishAt is { } publishAt ? publishAt : menu.DeadlineAt)));
        var text = new StringBuilder(await texts.GetAsync(
            "cook.today",
            owner.Language,
            cookId,
            cancellationToken,
            ("date", Date(menu.Date)),
            ("state", state),
            ("orders", data.Orders.Count.ToString(CultureInfo.InvariantCulture)),
            ("total", DeadlineSummary.Format(data.Total, owner.Language))));
        await AppendAddressesAsync(text, data, owner.Language, cookId, cancellationToken);
        await messenger.SendAsync(owner, text.ToString(), cancellationToken);
    }

    /// <summary><c>/summary</c>: the summary of today's menu now — final after the deadline, else the current state.</summary>
    public async Task CurrentSummaryAsync(long cookId, CookChat owner, CancellationToken cancellationToken)
    {
        if (await TodayMenuAsync(cookId, cancellationToken) is not { Status: MenuStatus.Open or MenuStatus.Closed or MenuStatus.Delivered } menu)
        {
            await messenger.SendAsync(owner, await texts.GetAsync("cook.no_menu_today", owner.Language, cookId, cancellationToken), cancellationToken);
            return;
        }

        await messenger.SendAsync(owner, await summary.RenderAsync(menu.Id, cookId, owner.Language, cancellationToken), cancellationToken);
    }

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
