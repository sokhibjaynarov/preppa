using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Telegram.Bot.Types.ReplyMarkups;

namespace Oshpazim.Api.Telegram.MenuPosts;

/// <param name="Text">The caption (photo post) or message text, plain text.</param>
/// <param name="PhotoKey">R2 key of the post photo (first dish with a photo, else the cook's photo), or null.</param>
public sealed record RenderedMenuPost(string Text, string? PhotoKey, InlineKeyboardMarkup Markup);

/// <summary>
/// Builds one group's menu post (SPEC "Menyu posti"): in the group's language, the dishes with prices, portions left
/// and "tugadi", the deadline and delivery window, and the bonus progress of the offices linked to this group only.
/// The button is a url button (web_app buttons do not work in groups): the Main Mini App link when the bot has one,
/// else the two-click <c>?start=m_&lt;menuId&gt;</c> path. Platform code: reads across cooks explicitly.
/// </summary>
public sealed class MenuPostRenderer(OshpazimDbContext db)
{
    private static readonly NumberFormatInfo Money = new() { NumberGroupSeparator = " ", NumberGroupSizes = [3] };

    public async Task<RenderedMenuPost> RenderAsync(long menuId, long groupId, CancellationToken cancellationToken)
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

        var text = new StringBuilder();
        text.AppendLine(Fill(texts, "menu_post.title", ("date", menu.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture))));
        text.AppendLine();
        foreach (var item in items)
        {
            text.Append(Fill(texts, "menu_post.dish", ("name", item.Name), ("price", item.Price.ToString("#,0", Money))));
            var left = item.PortionLimit is int limit ? Math.Max(0, limit - item.SoldCount) : (int?)null;
            if (item.SoldOut || left == 0)
            {
                text.Append(Fill(texts, "menu_post.sold_out"));
            }
            else if (left is int count)
            {
                text.Append(Fill(texts, "menu_post.left", ("count", count.ToString(CultureInfo.InvariantCulture))));
            }

            text.AppendLine();
        }

        text.AppendLine();
        text.AppendLine(Fill(texts, "menu_post.deadline", ("time", Time(menu.DeadlineAt))));
        if (menu.DeliveryFrom is { } from && menu.DeliveryTo is { } to)
        {
            text.AppendLine(Fill(texts, "menu_post.delivery", ("from", Time(from)), ("to", Time(to))));
        }

        var bonusLines = await BonusLinesAsync(menu.CookId, menuId, groupId, texts, cancellationToken);
        if (bonusLines.Count > 0)
        {
            text.AppendLine();
            foreach (var line in bonusLines)
            {
                text.AppendLine(line);
            }
        }

        var link = bot.HasMainWebApp == true
            ? $"https://t.me/{bot.Username}?startapp=m_{menuId}"
            : $"https://t.me/{bot.Username}?start=m_{menuId}";
        var markup = new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl(Fill(texts, "menu_post.button"), link));
        var photoKey = items.Select(item => item.PhotoKey).FirstOrDefault(key => key is not null) ?? cook.PhotoKey;
        return new RenderedMenuPost(text.ToString().TrimEnd(), photoKey, markup);
    }

    /// <summary>
    /// One line per active bonus rule of each office linked to the group (office rules and all-office rules), with
    /// that office's live orders on this menu. No linked office: no lines at all, so no company sees another's.
    /// </summary>
    private async Task<List<string>> BonusLinesAsync(
        long cookId, long menuId, long groupId, Dictionary<string, string> texts, CancellationToken cancellationToken)
    {
        var offices = await Rows(db.GroupOffices).Where(link => link.GroupId == groupId)
            .Join(Rows(db.Offices).Where(office => office.Active), link => link.OfficeId, office => office.Id, (_, office) => new { office.Id, office.Name })
            .OrderBy(office => office.Name)
            .ToListAsync(cancellationToken);
        if (offices.Count == 0)
        {
            return [];
        }

        var officeIds = offices.Select(office => office.Id).ToList();
        var counts = await Rows(db.Orders)
            .Where(order => order.MenuId == menuId && order.Status != OrderStatus.Cancelled && officeIds.Contains(order.OfficeId))
            .GroupBy(order => order.OfficeId)
            .Select(group => new { OfficeId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.OfficeId, row => row.Count, cancellationToken);
        var rules = await Rows(db.BonusRules).Where(rule => rule.CookId == cookId && rule.Active)
            .OrderBy(rule => rule.Type).ThenBy(rule => rule.Threshold)
            .ToListAsync(cancellationToken);

        var lines = new List<string>();
        foreach (var office in offices)
        {
            var count = counts.GetValueOrDefault(office.Id);
            foreach (var rule in rules.Where(rule => rule.OfficeId is null || rule.OfficeId == office.Id))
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
                    ("office", office.Name),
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
