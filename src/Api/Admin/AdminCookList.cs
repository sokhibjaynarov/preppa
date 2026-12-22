using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Preppa.Api.Auth;
using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Conventions;

namespace Preppa.Api.Admin;

/// <summary>Query of <c>GET /api/admin/cooks</c> and its CSV.</summary>
/// <param name="Status">A cook status (<c>trial</c>, <c>active</c>, <c>past_due</c>, <c>suspended</c>, <c>churned</c>).</param>
/// <param name="Activity"><c>weekly_active</c>, <c>at_risk</c> (2+ work days without a menu) or <c>inactive</c>.</param>
/// <param name="Q">Name contains, or a phone-shaped query (digits and separators) matches the phone digits.</param>
/// <param name="Sort"><c>name</c>, <c>status</c>, <c>trial_ends_at</c>, <c>orders_7_days</c>, <c>last_activity</c>, <c>streak</c>, <c>debt</c>.</param>
/// <param name="Dir"><c>asc</c> or <c>desc</c>.</param>
public sealed record CookListQuery(string? Status, long? PlanId, string? Activity, string? Source, string? Q, string? Sort, string? Dir);

/// <param name="Phone">Whole for the owner, masked for support.</param>
public sealed record CookListItem(
    long Id,
    string Name,
    string? Phone,
    string? District,
    CookStatus Status,
    long? PlanId,
    string? PlanName,
    DateTimeOffset? TrialEndsAt,
    string? Source,
    long Orders7Days,
    DateTimeOffset? LastActivity,
    int ActiveStreak,
    long PlatformDebt,
    bool WeeklyActive,
    int MissedMenuDays,
    bool HasOwner);

public sealed record CookListResponse(IReadOnlyList<CookListItem> Items, IReadOnlyList<string> Sources);

/// <summary>The panel's list of cooks and the same rows as CSV, with one filter, search and sort for both.</summary>
internal static class AdminCookList
{
    public static async Task<Results<Ok<CookListResponse>, ValidationProblem>> ListAsync(
        [AsParameters] CookListQuery query, ClaimsPrincipal user, PlatformStats stats, CancellationToken cancellationToken)
    {
        if (Validate(query) is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var cooks = await stats.CooksAsync(stats.Now, null, cancellationToken);
        var sources = cooks.Select(cook => cook.Source).OfType<string>().Distinct().Order(StringComparer.Ordinal).ToList();
        return TypedResults.Ok(new CookListResponse(Filter(cooks, query, PhoneMask.IsOwner(user)), sources));
    }

    public static async Task<Results<FileContentHttpResult, ValidationProblem>> CsvAsync(
        [AsParameters] CookListQuery query,
        ClaimsPrincipal user,
        PlatformStats stats,
        PreppaDbContext db,
        CancellationToken cancellationToken)
    {
        if (Validate(query) is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var isOwner = PhoneMask.IsOwner(user);
        var rows = Filter(await stats.CooksAsync(stats.Now, null, cancellationToken), query, isOwner);

        // "CSV eksport audit'ga yoziladi": who exported what, not the rows themselves.
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = isOwner ? AuditActorType.Owner : AuditActorType.Support,
            ActorUserId = user.GetUserId(),
            Action = "cooks.csv_export",
            Entity = "cooks",
            After = JsonSerializer.Serialize(new { rows = rows.Count, status = query.Status, plan_id = query.PlanId, activity = query.Activity, source = query.Source, q = query.Q }),
        });
        await db.SaveChangesAsync(cancellationToken);

        var csv = new StringBuilder();
        csv.AppendLine("id,name,phone,district,status,plan,trial_ends_at,source,orders_7_days,last_activity,active_streak,platform_debt");
        foreach (var row in rows)
        {
            csv.AppendJoin(',', [
                row.Id.ToString(CultureInfo.InvariantCulture),
                Cell(row.Name),
                Cell(row.Phone),
                Cell(row.District),
                SnakeCaseEnum.ToSnakeCase(row.Status.ToString()),
                Cell(row.PlanName),
                row.TrialEndsAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
                Cell(row.Source),
                row.Orders7Days.ToString(CultureInfo.InvariantCulture),
                row.LastActivity?.ToString("yyyy-MM-ddTHH:mm:ssK", CultureInfo.InvariantCulture) ?? "",
                row.ActiveStreak.ToString(CultureInfo.InvariantCulture),
                row.PlatformDebt.ToString(CultureInfo.InvariantCulture),
            ]);
            csv.AppendLine();
        }

        // UTF-8 with BOM, so Excel shows Uzbek and Russian names correctly.
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return TypedResults.File(bytes, "text/csv; charset=utf-8", "oshpazlar.csv");
    }

    private static Dictionary<string, string[]>? Validate(CookListQuery query)
    {
        var errors = new Dictionary<string, string[]>();
        if (query.Status is not null && ParseStatus(query.Status) is null)
        {
            errors["status"] = ["Unknown status."];
        }

        if (query.Activity is not (null or "weekly_active" or "at_risk" or "inactive"))
        {
            errors["activity"] = ["weekly_active, at_risk or inactive."];
        }

        if (query.Sort is not (null or "name" or "status" or "trial_ends_at" or "orders_7_days" or "last_activity" or "streak" or "debt"))
        {
            errors["sort"] = ["Unknown sort."];
        }

        if (query.Dir is not (null or "asc" or "desc"))
        {
            errors["dir"] = ["asc or desc."];
        }

        return errors.Count == 0 ? null : errors;
    }

    private static CookStatus? ParseStatus(string value) =>
        Enum.GetValues<CookStatus>().Where(status => SnakeCaseEnum.ToSnakeCase(status.ToString()) == value).Select(status => (CookStatus?)status).FirstOrDefault();

    private static List<CookListItem> Filter(IReadOnlyList<CookOverview> cooks, CookListQuery query, bool isOwner)
    {
        IEnumerable<CookOverview> rows = cooks;
        if (query.Status is not null)
        {
            var status = ParseStatus(query.Status);
            rows = rows.Where(cook => cook.Status == status);
        }

        if (query.PlanId is { } planId)
        {
            rows = rows.Where(cook => cook.PlanId == planId);
        }

        if (!string.IsNullOrEmpty(query.Source))
        {
            rows = rows.Where(cook => cook.Source == query.Source);
        }

        rows = query.Activity switch
        {
            "weekly_active" => rows.Where(cook => cook.WeeklyActive),
            "at_risk" => rows.Where(cook => CookMetrics.ChurnRisk(cook.Status, cook.MissedMenuDays)),
            "inactive" => rows.Where(cook => !cook.WeeklyActive),
            _ => rows,
        };

        if (query.Q?.Trim() is { Length: > 0 } q)
        {
            // Support never searches by the hidden digits: a phone match would reveal them one by one.
            rows = rows.Where(cook => CookTextSearch.Matches(cook.Name, cook.Phone, q, isOwner));
        }

        var descending = query.Dir == "desc";
        rows = (query.Sort ?? "name") switch
        {
            "status" => Order(rows, cook => cook.Status, descending),
            "trial_ends_at" => Order(rows, cook => cook.TrialEndsAt, descending),
            "orders_7_days" => Order(rows, cook => cook.Orders7Days, descending),
            "last_activity" => Order(rows, cook => cook.LastActivity, descending),
            "streak" => Order(rows, cook => cook.ActiveStreak, descending),
            "debt" => Order(rows, cook => cook.PlatformDebt, descending),
            _ => descending
                ? rows.OrderByDescending(cook => cook.Name, StringComparer.CurrentCultureIgnoreCase)
                : rows.OrderBy(cook => cook.Name, StringComparer.CurrentCultureIgnoreCase),
        };

        return rows.Select(cook => new CookListItem(
                cook.Id,
                cook.Name,
                PhoneMask.ForViewer(cook.Phone, isOwner),
                cook.District,
                cook.Status,
                cook.PlanId,
                cook.PlanName,
                cook.TrialEndsAt,
                cook.Source,
                cook.Orders7Days,
                cook.LastActivity,
                cook.ActiveStreak,
                cook.PlatformDebt,
                cook.WeeklyActive,
                cook.MissedMenuDays,
                cook.HasOwner))
            .ToList();
    }

    private static IOrderedEnumerable<CookOverview> Order<T>(IEnumerable<CookOverview> rows, Func<CookOverview, T> key, bool descending) =>
        (descending ? rows.OrderByDescending(key) : rows.OrderBy(key)).ThenBy(cook => cook.Id);

    /// <summary>A CSV cell: quoted when needed; a leading <c>= + - @</c> is neutralised (spreadsheet formula injection).</summary>
    private static string Cell(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        if (value[0] is '=' or '+' or '-' or '@' && !(value[0] == '+' && value.Skip(1).All(c => char.IsAsciiDigit(c) || c is ' ' or '*')))
        {
            value = "'" + value;
        }

        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }
}
