using Preppa.Infrastructure.Images;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Menus;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Telegram.Bot.Types.ReplyMarkups;

namespace Preppa.Api.Telegram.MenuPosts;

/// <param name="Text">The caption (photo post) or message text, plain text.</param>
/// <param name="PhotoKeys">
/// R2 keys of the post photo(s), in menu order: each set's photo (else its first photographed dish), then the listed
/// dishes' photos, no repeats (at most <see cref="PhotoCollage.MaxPhotos"/>, sent as one collage), else just the cook's
/// photo, else none (a text post).
/// </param>
/// <param name="Markup">The order button; null once orders are closed (an edit without markup removes the button).</param>
/// <param name="Closed">The menu takes no more orders: the text says "Qabul yopildi".</param>
public sealed record RenderedMenuPost(string Text, IReadOnlyList<string> PhotoKeys, InlineKeyboardMarkup? Markup, bool Closed);

/// <summary>
/// Builds one group's menu post (SPEC "Menyu posti"): in the group's language, the dishes with prices, portions left
/// and "tugadi", the deadline and delivery window (the address bonus lines went with 19-qadam).
/// The button is a url button (web_app buttons do not work in groups): the Main Mini App link when the bot has one,
/// else the two-click <c>?start=...</c> path. Both carry the menu and the signed group ref
/// (<c>m_&lt;menuId&gt;_g_&lt;groupId&gt;_&lt;signature&gt;</c>, <see cref="GroupRefs"/>), so the Mini App offers only this
/// group's addresses. Once the deadline has passed (or the menu closed) the post says "Qabul yopildi" under the title and
/// has no button (SPEC "Menyu posti", step 7). Platform code: reads across cooks explicitly.
/// </summary>
public sealed class MenuPostRenderer(PreppaDbContext db, GroupRefs groupRefs, TimeProvider time)
{
    /// <summary>Telegram's limit for a photo caption.</summary>
    public const int MaxCaption = 1024;

    /// <summary>Telegram's limit for a text message.</summary>
    public const int MaxText = 4096;

    /// <param name="maxLength">
    /// The text must fit (a photo caption: <see cref="MaxCaption"/>). Over it, the sets'
    /// "↳" composition lines, then lines from the end (an "…" line marks the cut; sets come first, so separate dishes go
    /// first); the title and the deadline always stay.
    /// </param>
    public async Task<RenderedMenuPost> RenderAsync(long menuId, long groupId, CancellationToken cancellationToken, int maxLength = MaxText)
    {
        var menu = await Rows(db.DailyMenus).SingleAsync(row => row.Id == menuId, cancellationToken);
        var group = await Rows(db.TgGroups).SingleAsync(row => row.Id == groupId, cancellationToken);
        var cook = await Rows(db.Cooks).Where(row => row.Id == menu.CookId).Select(row => new { row.PhotoKey }).SingleAsync(cancellationToken);
        var bot = await Rows(db.CookBots).Where(row => row.CookId == menu.CookId)
            .Select(row => new { row.Username, row.HasMainWebApp }).SingleAsync(cancellationToken);
        var texts = await TextsAsync(group.Language, menu.CookId, cancellationToken);

        // Step 17: sets first (by row), then the listed dishes by category; hidden component rows are never shown alone.
        var rows = await Rows(db.DailyMenuItems).Where(item => item.MenuId == menuId && item.Listed)
            .GroupJoin(Rows(db.Dishes), item => item.DishId, dish => (long?)dish.Id, (item, dishes) => new { item, dishes })
            .SelectMany(pair => pair.dishes.DefaultIfEmpty(), (pair, dish) => new { pair.item, dish })
            .GroupJoin(Rows(db.DishSets), pair => pair.item.SetId, set => (long?)set.Id, (pair, sets) => new { pair.item, pair.dish, sets })
            .SelectMany(pair => pair.sets.DefaultIfEmpty(), (pair, set) => new
            {
                pair.item.Id, pair.item.Price, IsSet = pair.item.SetId != null,
                Name = pair.dish != null ? pair.dish.Name : set!.Name,
                Category = pair.dish != null ? pair.dish.Category : (DishCategory?)null,
                PhotoKey = pair.dish != null ? pair.dish.PhotoKey : set!.PhotoKey,
            })
            .ToListAsync(cancellationToken);
        var items = rows.OrderBy(item => item.IsSet ? 0 : 1).ThenBy(item => item.Category).ThenBy(item => item.Id).ToList();
        var pool = await MenuPool.LoadAsync(db, menuId, cancellationToken, ignoreTenant: true);
        var setIds = items.Where(item => item.IsSet).Select(item => item.Id).ToList();
        var components = (await Rows(db.DailyMenuSetItems).Where(component => setIds.Contains(component.MenuItemId))
                .Join(Rows(db.Dishes), component => component.DishId, dish => dish.Id, (component, dish) => new
                {
                    component.Id, component.MenuItemId, component.Qty, dish.Name, dish.PhotoKey,
                })
                .ToListAsync(cancellationToken))
            .OrderBy(component => component.Id)
            .ToLookup(component => component.MenuItemId);

        // Cook bonuses (2026-12-16): the same bonuses on every listed row go once under the title, else "  + ..." under each row.
        var rowIds = items.Select(item => item.Id).ToList();
        var bonusLinks = (await Rows(db.MenuItemBonuses).Where(link => rowIds.Contains(link.MenuItemId))
                .Join(Rows(db.BonusItems), link => link.BonusItemId, bonus => bonus.Id, (link, bonus) => new { link.MenuItemId, link.Position, bonus.Name })
                .ToListAsync(cancellationToken))
            .OrderBy(link => link.Position)
            .ToLookup(link => link.MenuItemId, link => link.Name);
        var rowBonuses = items.ToDictionary(item => item.Id, item => string.Join(", ", bonusLinks[item.Id]));
        var common = items.Count > 0 && rowBonuses.Values.Distinct().Count() == 1 && rowBonuses.Values.First().Length > 0
            ? rowBonuses.Values.First()
            : null;

        var closed = menu.Status != Domain.Menus.MenuStatus.Open || menu.DeadlineAt <= time.GetUtcNow();
        var title = Fill(texts, "menu_post.title", ("date", menu.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)));
        if (closed)
        {
            title += "\n" + Fill(texts, "menu_post.closed");
        }

        if (common is not null)
        {
            title += "\n" + Fill(texts, "menu_post.portion_bonus", ("bonuses", common));
        }

        var sections = menu.SellMode == MenuSellMode.Mixed && items.Any(item => item.IsSet) && items.Any(item => !item.IsSet);
        var lines = new List<PostLine>();
        var photos = new List<string?>();
        bool? section = null;
        foreach (var item in items)
        {
            if (sections && section != item.IsSet)
            {
                section = item.IsSet;
                if (lines.Count > 0)
                {
                    lines.Add(new PostLine("", LineKind.Gap));
                }

                lines.Add(new PostLine(Fill(texts, item.IsSet ? "menu_post.sets_header" : "menu_post.dishes_header"), LineKind.Header));
            }

            var line = new StringBuilder(Fill(texts, "menu_post.dish", ("name", item.Name), ("price", Deadlines.DeadlineSummary.Format(item.Price, group.Language))));
            var state = pool.State(item.Id);
            if (state.SoldOut)
            {
                line.Append(Fill(texts, "menu_post.sold_out"));
            }
            else if (state.Remaining is int count)
            {
                line.Append(Fill(texts, "menu_post.left", ("count", count.ToString(CultureInfo.InvariantCulture))));
            }

            lines.Add(new PostLine(line.ToString(), LineKind.Item));
            photos.Add(item.PhotoKey);
            if (item.IsSet)
            {
                var parts = components[item.Id].ToList();
                photos[^1] ??= parts.Select(part => part.PhotoKey).FirstOrDefault(key => key is not null);
                if (parts.Count > 0)
                {
                    var names = string.Join(", ", parts.Select(part =>
                        part.Qty > 1 ? string.Create(CultureInfo.InvariantCulture, $"{part.Name} × {part.Qty}") : part.Name));
                    lines.Add(new PostLine(Fill(texts, "menu_post.set_items", ("items", names)), LineKind.Component));
                }
            }

            if (common is null && rowBonuses[item.Id].Length > 0)
            {
                lines.Add(new PostLine("  + " + rowBonuses[item.Id], LineKind.Component));
            }
        }

        var times = new List<string> { Fill(texts, "menu_post.deadline", ("time", Time(menu.DeadlineAt))) };
        if (menu.DeliveryFrom is { } from && menu.DeliveryTo is { } to)
        {
            times.Add(Fill(texts, "menu_post.delivery", ("from", Time(from)), ("to", Time(to))));
        }

        var text = Fit(title, lines, times, maxLength);

        var payload = StartPayload(menuId, groupRefs.Create(groupId));
        var link = StartUrl(bot.Username, bot.HasMainWebApp, payload);
        var markup = closed ? null : new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl(Fill(texts, "menu_post.button"), link));
        List<string> photoKeys = [.. photos.OfType<string>().Distinct().Take(PhotoCollage.MaxPhotos)];
        if (photoKeys.Count == 0 && cook.PhotoKey is { } cookKey)
        {
            photoKeys.Add(cookKey);
        }

        return new RenderedMenuPost(text, photoKeys, markup, closed);
    }

    /// <summary>Opens the Mini App at once where the bot has a main one, else the bot's chat, which answers with its button.</summary>
    public static string StartUrl(string username, bool? hasMainWebApp, string payload) =>
        $"https://t.me/{username}?{(hasMainWebApp == true ? "startapp" : "start")}={payload}";

    /// <summary>The menu alone, for somebody who does not come from a group (a cook's site).</summary>
    public static string StartPayload(long menuId) => string.Create(CultureInfo.InvariantCulture, $"m_{menuId}");

    /// <summary><c>m_&lt;menuId&gt;_g_&lt;groupRef&gt;</c>: at most 59 characters, within Telegram's 64 for a start parameter.</summary>
    public static string StartPayload(long menuId, string groupRef) =>
        string.Create(CultureInfo.InvariantCulture, $"m_{menuId}_g_{groupRef}");

    private enum LineKind
    {
        Item,

        /// <summary>A set's "↳" composition line or a row's "  + bonuses" line: dropped before any item line.</summary>
        Component,

        /// <summary>"Setlar:" / "Alohida taomlar:" in a mixed menu.</summary>
        Header,

        /// <summary>The empty line between the two sections.</summary>
        Gap,
    }

    private sealed record PostLine(string Text, LineKind Kind);

    private static string Fit(string title, List<PostLine> lines, List<string> times, int maxLength)
    {
        static string Compose(string title, IEnumerable<string> lines, List<string> times)
        {
            var blocks = new List<string> { title, string.Join('\n', lines), string.Join('\n', times) };
            return string.Join("\n\n", blocks.Where(block => block.Length > 0));
        }

        var all = lines.Select(line => line.Text).ToList();
        var full = Compose(title, all, times);
        if (full.Length <= maxLength)
        {
            return full;
        }

        var items = lines.Where(line => line.Kind != LineKind.Component).ToList();
        for (var keep = items.Count; keep >= 0; keep--)
        {
            IEnumerable<string> shown;
            if (keep == items.Count)
            {
                shown = items.Select(line => line.Text);
            }
            else
            {
                // No section header or empty line right before the "…": the cut never leaves a dangling "Alohida taomlar:".
                var kept = items.Take(keep).ToList();
                while (kept.Count > 0 && kept[^1].Kind is LineKind.Header or LineKind.Gap)
                {
                    kept.RemoveAt(kept.Count - 1);
                }

                shown = kept.Select(line => line.Text).Append("…");
            }

            var text = Compose(title, shown, times);
            if (text.Length <= maxLength)
            {
                return text;
            }
        }

        var last = Compose(title, ["…"], times);
        return last[..Math.Min(maxLength, last.Length)];
    }

    /// <summary>Every <c>menu_post.*</c> text in one query: the cook's own beats shared, the language beats Uzbek.</summary>
    private async Task<Dictionary<string, string>> TextsAsync(Language language, long cookId, CancellationToken cancellationToken)
    {
        var rows = await db.MessageTemplates.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(template => template.Key.StartsWith("menu_post.")
                && (template.Lang == language || template.Lang == Language.Uz)
                && (template.CookId == null || template.CookId == cookId))
            .Select(template => new { template.Key, template.Lang, template.CookId, template.Text })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(row => row.Key)
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(row => row.CookId is not null).ThenByDescending(row => row.Lang == language).First().Text);
    }

    private static string Fill(Dictionary<string, string> texts, string key, params (string Name, string Value)[] values)
    {
        var text = new StringBuilder(texts.GetValueOrDefault(key, key));
        foreach (var (name, value) in values)
        {
            text.Replace("{" + name + "}", value);
        }

        return text.ToString();
    }

    private static string Time(DateTimeOffset instant) =>
        TashkentTime.TimeOfDay(instant).ToString("HH:mm", CultureInfo.InvariantCulture);

    private static IQueryable<T> Rows<T>(DbSet<T> set)
        where T : class => set.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking();
}
