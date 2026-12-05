using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Oshpazim.Api.Admin;
using Oshpazim.Api.Deadlines;
using Oshpazim.Api.Telegram;
using Oshpazim.Domain;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Conventions;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Owner;

/// <summary>Where the admin panel lives, for links in owner-bot replies (<c>Admin:PanelUrl</c>, env <c>ADMIN_URL</c>).</summary>
public sealed class AdminPanelOptions
{
    public const string SectionName = "Admin";

    /// <summary>e.g. <c>https://admin.oshpazim.uz</c>; empty: replies carry no link.</summary>
    public string PanelUrl { get; set; } = "";
}

/// <summary>An admin as the platform bot sees them: their chat, language and role.</summary>
public sealed record AdminRecipient(long TelegramUserId, Language Language, AdminRole Role)
{
    public bool IsOwner => Role == AdminRole.Owner;
}

/// <summary>
/// The platform bot's owner mode (SPEC "Owner-bot va bildirishnomalar"): the nightly report and the commands
/// <c>/stats</c>, <c>/cook</c>, <c>/errors</c>, <c>/trials</c> for the Telegram ids in <c>admin_users</c> (owner
/// and support; support sees phones masked and cannot search by phone). Every number comes from
/// <see cref="PlatformStats"/>, the same formulas the panel uses.
/// </summary>
public sealed class OwnerBot(
    OshpazimDbContext db, PlatformStats stats, BotTexts texts, IOptions<AdminPanelOptions> panel)
{
    public const int CookMatches = 5;
    public const int ErrorCount = 10;

    /// <summary>The admin behind a Telegram id, or null for everyone else.</summary>
    public async Task<AdminRecipient?> AdminAsync(long telegramUserId, CancellationToken cancellationToken) =>
        await (
                from admin in db.AdminUsers
                join user in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on admin.UserId equals user.Id
                where user.TelegramUserId == telegramUserId && user.DeletedAt == null
                select new AdminRecipient(telegramUserId, user.Language, admin.Role))
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>Every owner (the nightly report's readers).</summary>
    public async Task<IReadOnlyList<AdminRecipient>> OwnersAsync(CancellationToken cancellationToken) =>
        await (
                from admin in db.AdminUsers
                join user in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on admin.UserId equals user.Id
                where admin.Role == AdminRole.Owner && user.TelegramUserId != null && user.DeletedAt == null
                select new AdminRecipient(user.TelegramUserId!.Value, user.Language, admin.Role))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

    /// <summary>
    /// "Kechki hisobot": today's active cooks, orders and GMV; a line per working cook (<c>[OK]</c> with addresses, or
    /// <c>[!]</c> with 0 orders and the work days without a menu); trials ending within 3 days; the last 24 hours'
    /// errors and bot removals. Read after the stats view was refreshed.
    /// </summary>
    /// <param name="onlyCookIds">Only these cooks (tests share one database); null: every cook.</param>
    public async Task<string> NightlyReportAsync(
        Language language, DateTimeOffset now, IReadOnlyCollection<long>? onlyCookIds, CancellationToken cancellationToken)
    {
        var all = await stats.CooksAsync(now, onlyCookIds, cancellationToken);
        var cooks = all.Where(cook => CookMetrics.IsWorking(cook.Status)).ToList();
        var totals = PlatformTotals.Of(all);
        var today = TashkentTime.Today(now);
        var t = new Texts(await texts.GetAllAsync("owner.", language, null, cancellationToken));

        var report = new StringBuilder();
        report.Append(BotTexts.Fill(t["owner.report.title"], ("date", Date(today)))).Append('\n');
        report.Append(BotTexts.Fill(
            t["owner.report.totals"],
            ("active", Number(totals.ActiveToday)),
            ("cooks", Number(totals.Cooks)),
            ("orders", Number(totals.OrdersToday)),
            ("gmv", DeadlineSummary.Format(totals.GmvToday)))).Append('\n');
        report.Append('\n');

        if (cooks.Count == 0)
        {
            report.Append(t["owner.report.no_cooks"]).Append('\n');
        }

        var addresses = await AddressOrdersAsync(cooks.Select(cook => cook.Id).ToList(), today, t, cancellationToken);
        foreach (var cook in cooks
                     .OrderByDescending(cook => cook.ActiveToday)
                     .ThenByDescending(cook => cook.OrdersToday)
                     .ThenBy(cook => cook.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var mark = cook.ActiveToday ? "[OK]" : cook.WorkDayToday ? "[!] " : "[-] ";
            var tail = new StringBuilder();
            var cookAddresses = addresses[cook.Id].ToList();
            if (cookAddresses.Count > 1)
            {
                // Orders -1: the personal addresses' entry, already "shaxsiy N".
                tail.Append(" (").AppendJoin(", ", cookAddresses.Select(address => address.Orders < 0 ? address.Name : $"{address.Name} {Number(address.Orders)}")).Append(')');
            }

            if (!cook.ActiveToday && cook.MissedMenuDays > 0)
            {
                tail.Append(BotTexts.Fill(t["owner.report.no_menu_days"], ("days", Number(cook.MissedMenuDays))));
            }
            else if (!cook.WorkDayToday && !cook.MenuToday)
            {
                tail.Append(t["owner.report.day_off"]);
            }

            report.Append(BotTexts.Fill(
                t["owner.report.cook"], ("mark", mark), ("cook", cook.Name), ("orders", Number(cook.OrdersToday)), ("addresses", tail.ToString()))).Append('\n');
        }

        var trials = cooks
            .Where(cook => cook.Status == CookStatus.Trial && cook.TrialEndsAt is { } end
                && CookMetrics.TrialDaysLeft(end, now) is >= 0 and <= CookMetrics.TrialEndingDays)
            .OrderBy(cook => cook.TrialEndsAt)
            .Select(cook => BotTexts.Fill(
                t["owner.report.trial_item"], ("cook", cook.Name), ("days", Number(CookMetrics.TrialDaysLeft(cook.TrialEndsAt!.Value, now)))))
            .ToList();
        if (trials.Count > 0)
        {
            report.Append('\n');
            report.Append(BotTexts.Fill(t["owner.report.trials"], ("list", string.Join(", ", trials)))).Append('\n');
        }

        var since = now.AddHours(-24);
        var ids = all.Select(cook => cook.Id).ToList();
        var errors = await db.BotErrors.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .CountAsync(error => error.CreatedAt >= since && (error.CookId == null ? onlyCookIds == null : ids.Contains(error.CookId.Value)), cancellationToken);
        var removed = await db.TgGroups.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .CountAsync(group => ids.Contains(group.CookId) && group.BotRemovedAt >= since, cancellationToken);
        report.Append('\n');
        report.Append(BotTexts.Fill(t["owner.report.errors"], ("errors", Number(errors)), ("removed", Number(removed))));
        return report.ToString();
    }

    /// <summary><c>/stats</c>: today and the last 7 days.</summary>
    public Task<string> StatsAsync(AdminRecipient admin, CancellationToken cancellationToken) =>
        StatsAsync(admin, null, cancellationToken);

    /// <param name="onlyCookIds">Only these cooks (tests share one database); null: every cook.</param>
    public async Task<string> StatsAsync(
        AdminRecipient admin, IReadOnlyCollection<long>? onlyCookIds, CancellationToken cancellationToken)
    {
        var now = stats.Now;
        var all = await stats.CooksAsync(now, onlyCookIds, cancellationToken);
        var totals = PlatformTotals.Of(all);
        return await texts.GetAsync(
            "owner.stats",
            admin.Language,
            null,
            cancellationToken,
            ("date", Date(TashkentTime.Today(now))),
            ("active", Number(totals.ActiveToday)),
            ("cooks", Number(totals.Cooks)),
            ("orders", Number(totals.OrdersToday)),
            ("gmv", DeadlineSummary.Format(totals.GmvToday)),
            ("weekly", Number(totals.WeeklyActive)),
            ("orders7", Number(totals.Orders7Days)),
            ("gmv7", DeadlineSummary.Format(totals.Gmv7Days)),
            ("trials", Number(all.Count(cook => cook.Status == CookStatus.Trial))),
            ("mrr", DeadlineSummary.Format(await stats.MrrAsync(all, cancellationToken))));
    }

    /// <summary><c>/cook &lt;name or phone&gt;</c>: one cook's short card with the panel link, or the matches to choose from.</summary>
    public async Task<string> CookAsync(AdminRecipient admin, string query, CancellationToken cancellationToken)
    {
        var t = new Texts(await texts.GetAllAsync("owner.", admin.Language, null, cancellationToken));
        query = query.Trim();
        if (query.Length == 0)
        {
            return t["owner.cook.usage"];
        }

        var digits = new string(query.Where(char.IsAsciiDigit).ToArray());
        var cooks = await stats.CooksAsync(stats.Now, null, cancellationToken);
        var matches = cooks
            .Where(cook => cook.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || (admin.IsOwner && digits.Length >= 3 && cook.Phone is { } phone && phone.Contains(digits, StringComparison.Ordinal)))
            .OrderBy(cook => cook.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        // An exact name wins over longer names that contain it.
        if (matches.Count > 1 && matches.Where(cook => string.Equals(cook.Name, query, StringComparison.CurrentCultureIgnoreCase)).ToList() is [var exact])
        {
            matches = [exact];
        }

        switch (matches)
        {
            case []:
                return BotTexts.Fill(t["owner.cook.not_found"], ("query", query));

            case [var cook]:
                var card = BotTexts.Fill(
                    t["owner.cook.card"],
                    ("cook", cook.Name),
                    ("status", t["owner.status." + SnakeCaseEnum.ToSnakeCase(cook.Status.ToString())]),
                    ("phone", PhoneMask.ForViewer(cook.Phone, admin.IsOwner) ?? "—"),
                    ("district", cook.District ?? "—"),
                    ("plan", cook.PlanName ?? "—"),
                    ("trial", cook.TrialEndsAt is { } end ? Date(TashkentTime.Today(end)) : "—"),
                    ("orders", Number(cook.Orders7Days)),
                    ("streak", Number(cook.ActiveStreak)),
                    ("last", cook.LastActivity is { } last ? DateTime(last) : "—"));
                return PanelLink(cook.Id) is { } link ? card + "\n" + link : card;

            default:
                var list = string.Join('\n', matches.Take(CookMatches).Select(match =>
                    $"• {match.Name} ({PhoneMask.ForViewer(match.Phone, admin.IsOwner) ?? "—"})"));
                return BotTexts.Fill(t["owner.cook.many"], ("count", Number(matches.Count)), ("list", list));
        }
    }

    /// <summary><c>/errors</c>: the last 10 Telegram errors, platform-wide.</summary>
    public async Task<string> ErrorsAsync(AdminRecipient admin, CancellationToken cancellationToken)
    {
        var t = new Texts(await texts.GetAllAsync("owner.", admin.Language, null, cancellationToken));
        var errors = await (
                from error in db.BotErrors.IgnoreQueryFilters([TenantFilter.Name])
                join cook in db.Cooks.IgnoreQueryFilters([TenantFilter.Name]) on error.CookId equals cook.Id into cooks
                from cook in cooks.DefaultIfEmpty()
                orderby error.CreatedAt descending, error.Id descending
                select new { error.CreatedAt, Cook = cook == null ? null : cook.DisplayName, error.Method, error.ErrorCode, error.Description })
            .AsNoTracking()
            .Take(ErrorCount)
            .ToListAsync(cancellationToken);
        if (errors.Count == 0)
        {
            return t["owner.errors.none"];
        }

        var reply = new StringBuilder(t["owner.errors.title"]);
        foreach (var error in errors)
        {
            reply.Append('\n').Append(BotTexts.Fill(
                t["owner.errors.item"],
                ("time", DateTime(error.CreatedAt)),
                ("bot", error.Cook ?? t["owner.platform_bot"]),
                ("method", error.Method),
                ("code", error.ErrorCode?.ToString(CultureInfo.InvariantCulture) ?? "—"),
                ("description", error.Description ?? "")));
        }

        return reply.ToString();
    }

    /// <summary><c>/trials</c>: cooks on trial and the days left, soonest first.</summary>
    public async Task<string> TrialsAsync(AdminRecipient admin, CancellationToken cancellationToken)
    {
        var t = new Texts(await texts.GetAllAsync("owner.", admin.Language, null, cancellationToken));
        var now = stats.Now;
        var trials = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(cook => cook.Status == CookStatus.Trial)
            .OrderBy(cook => cook.TrialEndsAt)
            .ThenBy(cook => cook.DisplayName)
            .Select(cook => new { cook.DisplayName, cook.TrialEndsAt })
            .ToListAsync(cancellationToken);
        if (trials.Count == 0)
        {
            return t["owner.trials.none"];
        }

        var reply = new StringBuilder(t["owner.trials.title"]);
        foreach (var cook in trials)
        {
            var line = cook.TrialEndsAt is not { } end
                ? BotTexts.Fill(t["owner.trials.item_open"], ("cook", cook.DisplayName))
                : CookMetrics.TrialDaysLeft(end, now) is var days and >= 0
                    ? BotTexts.Fill(t["owner.trials.item"], ("cook", cook.DisplayName), ("days", Number(days)), ("date", Date(TashkentTime.Today(end))))
                    : BotTexts.Fill(t["owner.trials.item_over"], ("cook", cook.DisplayName), ("date", Date(TashkentTime.Today(end))));
            reply.Append('\n').Append(line);
        }

        return reply.ToString();
    }

    private string? PanelLink(long cookId) =>
        panel.Value.PanelUrl is { Length: > 0 } url ? $"{url.TrimEnd('/')}/cooks/{cookId.ToString(CultureInfo.InvariantCulture)}" : null;

    /// <summary>
    /// Non-cancelled orders of the date's menus per shared address, for the report's "(IT Park 12, Bank 19, shaxsiy 3)".
    /// Personal addresses are only counted together (SPEC "Manzillar va xarita": the owner never sees their names).
    /// </summary>
    private async Task<ILookup<long, (string Name, long Orders)>> AddressOrdersAsync(
        List<long> cookIds, DateOnly date, Texts t, CancellationToken cancellationToken)
    {
        var rows = await (
                from order in db.Orders.IgnoreQueryFilters([TenantFilter.Name])
                join menu in db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]) on order.MenuId equals menu.Id
                join address in db.Addresses.IgnoreQueryFilters([TenantFilter.Name]) on order.AddressId equals address.Id
                where cookIds.Contains(order.CookId) && menu.Date == date && order.Status != OrderStatus.Cancelled
                group order by new
                {
                    order.CookId,
                    Id = address.Kind == AddressKind.Shared ? address.Id : 0,
                    Name = address.Kind == AddressKind.Shared ? address.Name : null,
                } into addressGroup
                select new { addressGroup.Key.CookId, addressGroup.Key.Name, Orders = (long)addressGroup.Count() })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return rows
            .OrderBy(row => row.Name is null)
            .ThenByDescending(row => row.Orders)
            .ThenBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToLookup(
                row => row.CookId,
                row => row.Name is { } name
                    ? (name, row.Orders)
                    : (BotTexts.Fill(t["owner.report.personal"], ("count", Number(row.Orders))), -1L));
    }

    /// <summary>Texts by key; a missing one shows its key (as <see cref="BotTexts.GetAsync"/> does) instead of failing.</summary>
    private sealed class Texts(IReadOnlyDictionary<string, string> texts)
    {
        public string this[string key] => texts.TryGetValue(key, out var text) ? text : key;
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Date(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    private static string DateTime(DateTimeOffset instant) =>
        instant.ToOffset(TashkentTime.Offset).ToString("dd.MM HH:mm", CultureInfo.InvariantCulture);
}
