using Oshpazim.Infrastructure.Images;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Telegram.Bot.Types.ReplyMarkups;

namespace Oshpazim.Api.Telegram.MenuPosts;

/// <param name="Text">The caption (photo post) or message text, plain text.</param>
/// <param name="PhotoKeys">
/// R2 keys of the post photo(s), in menu order: the photographed dishes (at most <see cref="PhotoCollage.MaxPhotos"/>,
/// sent as one collage), else just the cook's photo, else none (a text post).
/// </param>
/// <param name="Markup">The order button; null once orders are closed (an edit without markup removes the button).</param>
/// <param name="Closed">The menu takes no more orders: the text says "Qabul yopildi".</param>
public sealed record RenderedMenuPost(string Text, IReadOnlyList<string> PhotoKeys, InlineKeyboardMarkup? Markup, bool Closed);

/// <summary>
/// Builds one group's menu post (SPEC "Menyu posti"): in the group's language, the dishes with prices, portions left
/// and "tugadi", the deadline and delivery window, and the bonus progress of the addresses linked to this group only.
/// The button is a url button (web_app buttons do not work in groups): the Main Mini App link when the bot has one,
/// else the two-click <c>?start=...</c> path. Both carry the menu and the signed group ref
/// (<c>m_&lt;menuId&gt;_g_&lt;groupId&gt;_&lt;signature&gt;</c>, <see cref="GroupRefs"/>), so the Mini App offers only this
/// group's addresses. Once the deadline has passed (or the menu closed) the post says "Qabul yopildi" under the title and
/// has no button (SPEC "Menyu posti", step 7). Platform code: reads across cooks explicitly.
/// </summary>
public sealed class MenuPostRenderer(OshpazimDbContext db, GroupRefs groupRefs, TimeProvider time)
{
    private static readonly NumberFormatInfo Money = new() { NumberGroupSeparator = " ", NumberGroupSizes = [3] };

    /// <summary>Telegram's limit for a photo caption.</summary>
    public const int MaxCaption = 1024;

    /// <summary>Telegram's limit for a text message.</summary>
    public const int MaxText = 4096;

    /// <param name="maxLength">
    /// The text must fit (a photo caption: <see cref="MaxCaption"/>). Over it, the bonus lines go first, then dishes from
    /// the end (an "…" line marks the cut); the title and the deadline always stay.
    /// </param>
    public async Task<RenderedMenuPost> RenderAsync(long menuId, long groupId, CancellationToken cancellationToken, int maxLength = MaxText)
    {
        var menu = await Rows(db.DailyMenus).SingleAsync(row => row.Id == menuId, cancellationToken);
        var group = await Rows(db.TgGroups).SingleAsync(row => row.Id == groupId, cancellationToken);
        var cook = await Rows(db.Cooks).Where(row => row.Id == menu.CookId).Select(row => new { row.PhotoKey }).SingleAsync(cancellationToken);
        var bot = await Rows(db.CookBots).Where(row => row.CookId == menu.CookId)
            .Select(row => new { row.Username, row.HasMainWebApp }).SingleAsync(cancellationToken);
        var texts = await TextsAsync(group.Language, menu.CookId, cancellationToken);

        var items = await Rows(db.DailyMenuItems).Where(item => item.MenuId == menuId)
            .Join(Rows(db.Dishes), item => item.DishId, dish => dish.Id, (item, dish) => new
            {
                item.Id, dish.Name, dish.Category, dish.PhotoKey, item.Price, item.PortionLimit, item.SoldCount, item.SoldOut,
            })
            .OrderBy(item => item.Category).ThenBy(item => item.Id)
            .ToListAsync(cancellationToken);

        var closed = menu.Status != Domain.Menus.MenuStatus.Open || menu.DeadlineAt <= time.GetUtcNow();
        var title = Fill(texts, "menu_post.title", ("date", menu.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)));
        if (closed)
        {
            title += "\n" + Fill(texts, "menu_post.closed");
        }

        var dishLines = new List<string>();
        foreach (var item in items)
        {
            var line = new StringBuilder(Fill(texts, "menu_post.dish", ("name", item.Name), ("price", item.Price.ToString("#,0", Money))));
            var left = item.PortionLimit is int limit ? Math.Max(0, limit - item.SoldCount) : (int?)null;
            if (item.SoldOut || left == 0)
            {
                line.Append(Fill(texts, "menu_post.sold_out"));
            }
            else if (left is int count)
            {
                line.Append(Fill(texts, "menu_post.left", ("count", count.ToString(CultureInfo.InvariantCulture))));
            }

            dishLines.Add(line.ToString());
        }

        var times = new List<string> { Fill(texts, "menu_post.deadline", ("time", Time(menu.DeadlineAt))) };
        if (menu.DeliveryFrom is { } from && menu.DeliveryTo is { } to)
        {
            times.Add(Fill(texts, "menu_post.delivery", ("from", Time(from)), ("to", Time(to))));
        }

        var bonusLines = await BonusLinesAsync(menu.CookId, menuId, groupId, texts, cancellationToken);
        var text = Fit(title, dishLines, times, bonusLines, maxLength);

        var payload = StartPayload(menuId, groupRefs.Create(groupId));
        var link = bot.HasMainWebApp == true
            ? $"https://t.me/{bot.Username}?startapp={payload}"
            : $"https://t.me/{bot.Username}?start={payload}";
        var markup = closed ? null : new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl(Fill(texts, "menu_post.button"), link));
        List<string> photoKeys = [.. items.Select(item => item.PhotoKey).OfType<string>().Distinct().Take(PhotoCollage.MaxPhotos)];
        if (photoKeys.Count == 0 && cook.PhotoKey is { } cookKey)
        {
            photoKeys.Add(cookKey);
        }

        return new RenderedMenuPost(text, photoKeys, markup, closed);
    }

    /// <summary><c>m_&lt;menuId&gt;_g_&lt;groupRef&gt;</c>: at most 59 characters, within Telegram's 64 for a start parameter.</summary>
    public static string StartPayload(long menuId, string groupRef) =>
        string.Create(CultureInfo.InvariantCulture, $"m_{menuId}_g_{groupRef}");

    private static string Fit(string title, List<string> dishes, List<string> times, List<string> bonus, int maxLength)
    {
        static string Compose(string title, IEnumerable<string> dishes, List<string> times, List<string> bonus)
        {
            var blocks = new List<string> { title, string.Join('\n', dishes), string.Join('\n', times) };
            if (bonus.Count > 0)
            {
                blocks.Add(string.Join('\n', bonus));
            }

            return string.Join("\n\n", blocks.Where(block => block.Length > 0));
        }

        var full = Compose(title, dishes, times, bonus);
        if (full.Length <= maxLength)
        {
            return full;
        }

        for (var keep = dishes.Count; keep >= 0; keep--)
        {
            var shown = keep == dishes.Count ? dishes : dishes.Take(keep).Append("…");
            var text = Compose(title, shown, times, []);
            if (text.Length <= maxLength)
            {
                return text;
            }
        }

        return Compose(title, ["…"], times, [])[..Math.Min(maxLength, Compose(title, ["…"], times, []).Length)];
    }

    /// <summary>
    /// One line per active bonus rule of each shared address linked to the group (never a personal one) (address rules and all-address rules), with
    /// that address's live orders on this menu. No linked address: no lines at all, so no company sees another's.
    /// </summary>
    private async Task<List<string>> BonusLinesAsync(
        long cookId, long menuId, long groupId, Dictionary<string, string> texts, CancellationToken cancellationToken)
    {
        var addresses = await Rows(db.GroupAddresses).Where(link => link.GroupId == groupId)
            .Join(Rows(db.Addresses).Where(address => address.Active && address.Kind == AddressKind.Shared), link => link.AddressId, address => address.Id, (_, address) => new { address.Id, address.Name })
            .OrderBy(address => address.Name)
            .ToListAsync(cancellationToken);
        if (addresses.Count == 0)
        {
            return [];
        }

        var addressIds = addresses.Select(address => address.Id).ToList();
        var counts = await Rows(db.Orders)
            .Where(order => order.MenuId == menuId && order.Status != OrderStatus.Cancelled && addressIds.Contains(order.AddressId))
            .GroupBy(order => order.AddressId)
            .Select(group => new { AddressId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.AddressId, row => row.Count, cancellationToken);
        var rules = await Rows(db.BonusRules).Where(rule => rule.CookId == cookId && rule.Active)
            .OrderBy(rule => rule.Type).ThenBy(rule => rule.Threshold)
            .ToListAsync(cancellationToken);

        var lines = new List<string>();
        foreach (var address in addresses)
        {
            var count = counts.GetValueOrDefault(address.Id);
            foreach (var rule in rules.Where(rule => rule.AddressId is null || rule.AddressId == address.Id))
            {
                var key = "menu_post.bonus." + rule.Type switch
                {
                    BonusType.FreeDelivery => "free_delivery",
                    BonusType.Gift => "gift",
                    _ => "discount",
                };
                var (gift, percent) = ReadValue(rule.Value);
                lines.Add(Fill(
                    texts,
                    count >= rule.Threshold ? key + ".reached" : key,
                    ("address", address.Name),
                    ("count", count.ToString(CultureInfo.InvariantCulture)),
                    ("threshold", rule.Threshold.ToString(CultureInfo.InvariantCulture)),
                    ("left", Math.Max(0, rule.Threshold - count).ToString(CultureInfo.InvariantCulture)),
                    ("gift", gift ?? ""),
                    ("percent", percent?.ToString(CultureInfo.InvariantCulture) ?? "")));
            }
        }

        return lines;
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

    private static (string? Gift, int? Percent) ReadValue(string? value)
    {
        if (value is null)
        {
            return (null, null);
        }

        using var json = JsonDocument.Parse(value);
        return (
            json.RootElement.TryGetProperty("text", out var text) ? text.GetString() : null,
            json.RootElement.TryGetProperty("percent", out var percent) ? percent.GetInt32() : null);
    }

    private static string Time(DateTimeOffset instant) =>
        TashkentTime.TimeOfDay(instant).ToString("HH:mm", CultureInfo.InvariantCulture);

    private static IQueryable<T> Rows<T>(DbSet<T> set)
        where T : class => set.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking();
}
