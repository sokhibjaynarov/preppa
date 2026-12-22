using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain;
using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Conventions;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;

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

public sealed record CookDetailResponse(
    long Id,
    string Name,
    string? Phone,
    string? District,
    CookStatus Status,
    long? PlanId,
    string? PlanName,
    DateTimeOffset? TrialEndsAt,
    string? Source,
    string? Notes,
    DateTimeOffset CreatedAt,
    string? PhotoUrl,
    string? TelegramUsername,
    string? BotUsername,
    DateTimeOffset? LastActivity,
    long Orders7Days,
    int ActiveStreak,
    long PlatformDebt,
    string? TelegramLink,
    bool HasOwner);

/// <summary>
/// The owner's edit of a cook's "Umumiy" tab. Only what the request mentions changes, so a save never puts back a value
/// that a block, a payment or a job changed meanwhile; a null sent on purpose clears plan, source or notes. The
/// <c>expected…</c> fields are what the admin was looking at: if the cook no longer has that value, nothing is saved.
/// </summary>
public sealed class UpdateCookRequest
{
    public CookStatus? Status { get; init { field = value; HasStatus = true; } }

    public long? PlanId { get; init { field = value; HasPlanId = true; } }

    public string? Source { get; init { field = value; HasSource = true; } }

    public string? Notes { get; init { field = value; HasNotes = true; } }

    public CookStatus? ExpectedStatus { get; init; }

    /// <summary>Null means "no plan", so whether it was sent is tracked apart.</summary>
    public long? ExpectedPlanId { get; init { field = value; HasExpectedPlanId = true; } }

    [JsonIgnore]
    public bool HasStatus { get; private init; }

    [JsonIgnore]
    public bool HasPlanId { get; private init; }

    [JsonIgnore]
    public bool HasSource { get; private init; }

    [JsonIgnore]
    public bool HasNotes { get; private init; }

    [JsonIgnore]
    public bool HasExpectedPlanId { get; private init; }
}

/// <param name="ExpectedTrialEndsAt">The trial end the admin was looking at; when it has moved, nothing is added.</param>
public sealed record ExtendTrialRequest(int Days, DateTimeOffset? ExpectedTrialEndsAt = null);


public sealed record ActivityDay(DateOnly Date, long Orders, long Gmv, bool MenuPublished, bool Active);

public sealed record ActivityMenu(long Id, DateOnly Date, MenuStatus Status, long Orders, long Gmv);

/// <param name="IsSet">A set (step 17), ranked as one row by its set id; a dish row counts what was sold alone.</param>
public sealed record TopDish(string Name, long Qty, long Revenue, bool IsSet = false);

/// <summary>"Faollik" tab: the last 30 days.</summary>
public sealed record CookActivityResponse(
    IReadOnlyList<ActivityDay> Days,
    IReadOnlyList<ActivityMenu> Menus,
    long Orders,
    long Gmv,
    long AverageCheck,
    long UniqueCustomers,
    IReadOnlyList<TopDish> TopDishes);


/// <summary>
/// Admin panel cooks (SPEC "Super-admin panel" 2–3: list, "Umumiy" and "Faollik"). Reads for owner and support
/// (support sees phones masked); edits for the owner only, each with an <c>audit_log</c> row (before and after).
/// Admin code has no tenant: cook tables are read with the filter ignored on purpose.
/// </summary>
public static partial class AdminCookEndpoints
{
    public const int ActivityDays = 30;
    public const int TopDishesCount = 5;
    public const int MaxNotesLength = 2000;
    public const int MaxTrialExtensionDays = 90;

    /// <summary><c>cooks.source</c> of a cook the owner made in the panel.</summary>
    public const string AdminMadeSource = "admin";

    [GeneratedRegex("^[a-z0-9_]{1,32}$")]
    private static partial Regex SourcePattern();

    public static IEndpointRouteBuilder MapAdminCookEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Admin);
        group.MapGet("cooks", ListAsync);
        group.MapGet("cooks.csv", CsvAsync);
        group.MapGet("cooks/{id:long}", GetAsync);
        group.MapGet("cooks/{id:long}/activity", ActivityAsync);
        group.MapPut("cooks/{id:long}", UpdateAsync).RequireAuthorization(Policies.Owner);
        group.MapPost("cooks/{id:long}/extend-trial", ExtendTrialAsync).RequireAuthorization(Policies.Owner);
        group.MapPost("cooks", CreateAsync).RequireAuthorization(Policies.Owner).AsPhotoUpload();
        return endpoints;
    }

    private static async Task<Results<Ok<CookListResponse>, ValidationProblem>> ListAsync(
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

    private static async Task<Results<FileContentHttpResult, ValidationProblem>> CsvAsync(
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

    internal static async Task<Results<Ok<CookDetailResponse>, NotFound>> GetAsync(
        long id, ClaimsPrincipal user, PlatformStats stats, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken)
    {
        if ((await stats.CooksAsync(stats.Now, [id], cancellationToken)).SingleOrDefault() is not { } cook)
        {
            return TypedResults.NotFound();
        }

        // A left join: a cook made in the panel has no owner until it is handed over.
        var extra = await (
                from row in db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
                join owner in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on row.OwnerUserId equals owner.Id into owners
                from owner in owners.DefaultIfEmpty()
                where row.Id == id
                select new { row.Notes, row.PhotoKey, Username = owner == null ? null : owner.Username })
            .AsNoTracking()
            .SingleAsync(cancellationToken);
        var botUsername = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).Linked()
            .Where(bot => bot.CookId == id).Select(bot => bot.Username).FirstOrDefaultAsync(cancellationToken);

        return TypedResults.Ok(new CookDetailResponse(
            cook.Id,
            cook.Name,
            PhoneMask.ForViewer(cook.Phone, PhoneMask.IsOwner(user)),
            cook.District,
            cook.Status,
            cook.PlanId,
            cook.PlanName,
            cook.TrialEndsAt,
            cook.Source,
            extra.Notes,
            cook.CreatedAt,
            urls.For(extra.PhotoKey),
            extra.Username,
            botUsername,
            cook.LastActivity,
            cook.Orders7Days,
            cook.ActiveStreak,
            cook.PlatformDebt,
            TelegramLink(extra.Username, cook.Phone, PhoneMask.IsOwner(user)),
            cook.HasOwner));
    }

    /// <summary>
    /// <c>POST /api/admin/cooks</c> (owner only): a trial cook with no owner, no bot, no trial end and no plan (its
    /// trial starts when it is handed over), the platform's default work days, source <c>admin</c>. With a photo it is
    /// stored as the cook's (later the bot's) photo; a rejected photo makes no cook. Multipart, so a photo can come along.
    /// </summary>
    /// <param name="name">The cook's or the kitchen's name, 1–64 characters (it becomes the bot's name).</param>
    /// <param name="district">1–64 characters.</param>
    private static async Task<Results<Created<CookDetailResponse>, ValidationProblem, ProblemHttpResult, NotFound>> CreateAsync(
        [FromForm] string? name,
        [FromForm] string? district,
        IFormFile? file,
        ClaimsPrincipal user,
        PlatformStats stats,
        PreppaDbContext db,
        ImageUploads uploads,
        ImageUrls urls,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        name = SingleLine.Of(name) ?? "";
        district = SingleLine.Of(district) ?? "";
        var errors = new Dictionary<string, string[]>();
        if (name.Length is 0 or > BotProfileLimits.Name)
        {
            errors["name"] = [$"1–{BotProfileLimits.Name} characters."];
        }

        if (district.Length is 0 or > CookRegistration.MaxDistrictLength)
        {
            errors["district"] = [$"1–{CookRegistration.MaxDistrictLength} characters."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var now = time.GetUtcNow();
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            var cook = new Cook
            {
                OwnerUserId = null,
                DisplayName = name,
                District = district,
                Status = CookStatus.Trial,
                TrialEndsAt = null,
                PlanId = null,
                WorkDays = await PlatformSettings.DefaultWorkDaysAsync(db, cancellationToken),
                Source = AdminMadeSource,
                CreatedAt = now,
            };
            db.Cooks.Add(cook);
            await db.SaveChangesAsync(cancellationToken);

            // The photo needs the cook's id for its folder; a rejected one rolls the cook back (the transaction is not
            // committed). A photo stored but then not committed is only an orphan in R2.
            if (file is not null)
            {
                var (key, problem) = await CookPhotos.UploadAsync(file, $"cooks/{cook.Id}/photo", uploads, cancellationToken);
                if (problem is not null)
                {
                    return problem;
                }

                cook.PhotoKey = key;
            }

            db.AuditLog.Add(new AuditLogEntry
            {
                ActorType = AuditActorType.Owner,
                ActorUserId = user.GetUserId(),
                CookId = cook.Id,
                Action = "cook.created_by_admin",
                Entity = "cook",
                EntityId = cook.Id.ToString(CultureInfo.InvariantCulture),
                After = JsonSerializer.Serialize(new
                {
                    display_name = cook.DisplayName,
                    district = cook.District,
                    status = SnakeCaseEnum.ToSnakeCase(cook.Status.ToString()),
                    source = cook.Source,
                    work_days = cook.WorkDays,
                    photo = cook.PhotoKey is not null,
                }),
            });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            db.ChangeTracker.Clear();

            return await GetAsync(cook.Id, user, stats, db, urls, cancellationToken) is { Result: Ok<CookDetailResponse> { Value: { } detail } }
                ? TypedResults.Created($"/api/admin/cooks/{cook.Id.ToString(CultureInfo.InvariantCulture)}", detail)
                : TypedResults.NotFound();
        }
    }

    /// <summary>
    /// "Telegram'da yozish": the owner's username link; without one only the owner (who sees the whole phone) gets a
    /// <c>t.me/+&lt;digits&gt;</c> link, so support never gets the hidden phone through the link.
    /// </summary>
    internal static string? TelegramLink(string? username, string? phone, bool isOwner)
    {
        if (!string.IsNullOrWhiteSpace(username))
        {
            return "https://t.me/" + username.Trim().TrimStart('@');
        }

        if (!isOwner || phone is null)
        {
            return null;
        }

        var digits = new string(phone.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 0 ? null : "https://t.me/+" + digits;
    }

    private static async Task<Results<Ok<CookActivityResponse>, NotFound>> ActivityAsync(
        long id, PlatformStats stats, PreppaDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(cook => cook.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var now = stats.Now;
        var days = await stats.CookDaysAsync(id, now, ActivityDays, cancellationToken);
        var from = days[0].Date;
        var to = days[^1].Date;
        var byDate = days.ToDictionary(day => day.Date, day => day.Day);

        var menus = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .Where(menu => menu.CookId == id && menu.Date >= from && menu.Date <= to)
            .OrderByDescending(menu => menu.Date)
            .ThenByDescending(menu => menu.Id)
            .Select(menu => new { menu.Id, menu.Date, menu.Status })
            .ToListAsync(cancellationToken);

        // Orders belong to their menu's date (SPEC "Metrikalar ta'riflari"); cancelled orders never count.
        var orders = db.Orders.IgnoreQueryFilters([TenantFilter.Name])
            .Where(order => order.CookId == id && order.Status != OrderStatus.Cancelled)
            .Join(
                db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).Where(menu => menu.CookId == id && menu.Date >= from && menu.Date <= to),
                order => order.MenuId,
                menu => menu.Id,
                (order, _) => order);
        var uniqueCustomers = await orders.Select(order => order.CookCustomerId).Distinct().LongCountAsync(cancellationToken);
        var topDishes = await (
                from item in db.OrderItems.IgnoreQueryFilters([TenantFilter.Name])
                join order in orders on item.OrderId equals order.Id
                join menuItem in db.DailyMenuItems.IgnoreQueryFilters([TenantFilter.Name]) on item.MenuItemId equals menuItem.Id
                join dish in db.Dishes.IgnoreQueryFilters([TenantFilter.Name]) on menuItem.DishId equals (long?)dish.Id into dishes
                from dish in dishes.DefaultIfEmpty()
                join set in db.DishSets.IgnoreQueryFilters([TenantFilter.Name]) on menuItem.SetId equals (long?)set.Id into sets
                from set in sets.DefaultIfEmpty()
                where item.CookId == id
                group item by new { menuItem.DishId, menuItem.SetId, Name = dish != null ? dish.Name : set!.Name } into dishGroup
                select new
                {
                    dishGroup.Key.Name, IsSet = dishGroup.Key.SetId != null, Qty = dishGroup.Sum(item => (long)item.Qty), Revenue = dishGroup.Sum(item => item.LineTotal),
                })
            .OrderByDescending(dish => dish.Qty)
            .ThenBy(dish => dish.Name)
            .Take(TopDishesCount)
            .ToListAsync(cancellationToken);

        var totalOrders = days.Sum(day => day.Day.Orders);
        var totalGmv = days.Sum(day => day.Day.Gmv);
        return TypedResults.Ok(new CookActivityResponse(
            days.Select(day => new ActivityDay(day.Date, day.Day.Orders, day.Day.Gmv, day.Day.MenuPublished, day.Day.Active)).ToList(),
            menus.Select(menu =>
            {
                var day = menu.Status is MenuStatus.Open or MenuStatus.Closed or MenuStatus.Delivered
                    ? byDate.GetValueOrDefault(menu.Date)
                    : default;
                return new ActivityMenu(menu.Id, menu.Date, menu.Status, day.Orders, day.Gmv);
            }).ToList(),
            totalOrders,
            totalGmv,
            CookMetrics.AverageCheck(totalGmv, totalOrders),
            uniqueCustomers,
            topDishes.Select(dish => new TopDish(dish.Name, dish.Qty, dish.Revenue, dish.IsSet)).ToList()));
    }

    /// <summary>
    /// Locks the cook row (FOR UPDATE) for an owner's edit: two edits run one at a time on fresh data, and a menu
    /// publish (it takes the cook FOR SHARE before the menu) waits for the edit and sees its status.
    /// </summary>
    internal static async Task LockCookAsync(PreppaDbContext db, long id, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync($"SELECT id FROM cooks WHERE id = {id} FOR UPDATE", cancellationToken);

    private static async Task<Results<Ok<CookDetailResponse>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        long id,
        UpdateCookRequest request,
        ClaimsPrincipal user,
        PlatformStats stats,
        PreppaDbContext db,
        ImageUrls urls,
        CancellationToken cancellationToken)
    {
        var source = string.IsNullOrWhiteSpace(request.Source) ? null : request.Source.Trim();
        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        var errors = new Dictionary<string, string[]>();
        if (request.HasStatus && request.Status is null)
        {
            errors["status"] = ["Status is required."];
        }

        if (source is not null && !SourcePattern().IsMatch(source))
        {
            errors["source"] = ["Lowercase letters, digits and _ only, up to 32."];
        }

        if (notes?.Length > MaxNotesLength)
        {
            errors["notes"] = [$"At most {MaxNotesLength} characters."];
        }

        if (request.PlanId is { } planId)
        {
            var plan = await db.Plans.AsNoTracking().Where(row => row.Id == planId).Select(row => new { row.Active }).SingleOrDefaultAsync(cancellationToken);
            if (plan is null)
            {
                errors["planId"] = ["No such plan."];
            }
            else if (!plan.Active && !await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(cook => cook.Id == id && cook.PlanId == planId, cancellationToken))
            {
                // A deactivated plan stays with its cooks but is given to no one new.
                errors["planId"] = ["The plan is inactive."];
            }
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCookAsync(db, id, cancellationToken);
        var cook = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (cook is null)
        {
            return TypedResults.NotFound();
        }

        var before = Snapshot(cook);
        var wasSuspended = cook.Status == CookStatus.Suspended;
        if (request.ExpectedStatus is { } expected && expected != cook.Status)
        {
            return Changed("status_changed");
        }

        if (request.HasExpectedPlanId && request.ExpectedPlanId != cook.PlanId)
        {
            return Changed("plan_changed");
        }

        cook.Status = request.Status ?? cook.Status;
        cook.PlanId = request.HasPlanId ? request.PlanId : cook.PlanId;
        cook.Source = request.HasSource ? source : cook.Source;
        cook.Notes = request.HasNotes ? notes : cook.Notes;
        var after = Snapshot(cook);
        if (before != after)
        {
            db.AuditLog.Add(new AuditLogEntry
            {
                ActorType = AuditActorType.Owner,
                ActorUserId = user.GetUserId(),
                CookId = cook.Id,
                Action = "cook.update",
                Entity = "cooks",
                EntityId = cook.Id.ToString(CultureInfo.InvariantCulture),
                Before = before,
                After = after,
            });
        }

        await db.SaveChangesAsync(cancellationToken);

        // "suspended: Yangi menyu chiqarib bo'lmaydi": a menu scheduled for later is not published either. Publishing
        // takes the cook row FOR SHARE before the menu, so with the cook locked here no menu opens in between; the
        // status checks keep an already open menu as it is.
        if (!wasSuspended && cook.Status == CookStatus.Suspended)
        {
            await UnscheduleMenusAsync(db, id, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return (await GetAsync(id, user, stats, db, urls, cancellationToken)).Result switch
        {
            Ok<CookDetailResponse> ok => ok,
            _ => TypedResults.NotFound(),
        };
    }

    /// <summary>409: the cook changed since the admin's page read it; the title names what changed.</summary>
    private static ProblemHttpResult Changed(string title) => TypedResults.Problem(title: title, statusCode: StatusCodes.Status409Conflict);

    /// <summary>Scheduled menus of a cook that just became suspended go back to draft; their posts are dropped.</summary>
    internal static async Task UnscheduleMenusAsync(PreppaDbContext db, long id, CancellationToken cancellationToken)
    {
        var scheduled = db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.CookId == id && menu.Status == MenuStatus.Scheduled)
            .Select(menu => menu.Id);
        await db.MenuPosts.IgnoreQueryFilters([TenantFilter.Name])
            .Where(post => post.CookId == id && scheduled.Contains(post.MenuId))
            .ExecuteDeleteAsync(cancellationToken);
        await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.CookId == id && menu.Status == MenuStatus.Scheduled)
            .ExecuteUpdateAsync(
                set => set.SetProperty(menu => menu.Status, MenuStatus.Draft).SetProperty(menu => menu.PublishAt, (DateTimeOffset?)null),
                cancellationToken);
    }

    private static async Task<Results<Ok<CookDetailResponse>, NotFound, ValidationProblem, ProblemHttpResult>> ExtendTrialAsync(
        long id,
        ExtendTrialRequest request,
        ClaimsPrincipal user,
        PlatformStats stats,
        PreppaDbContext db,
        ImageUrls urls,
        CancellationToken cancellationToken)
    {
        if (request.Days is < 1 or > MaxTrialExtensionDays)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["days"] = [$"From 1 to {MaxTrialExtensionDays}."] });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCookAsync(db, id, cancellationToken);
        var cook = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (cook is null)
        {
            return TypedResults.NotFound();
        }

        if (cook.Status != CookStatus.Trial)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["status"] = ["Only a cook on trial has a trial to extend."] });
        }

        if (cook.OwnerUserId is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["status"] = ["A cook with no owner has no trial yet; it starts when the cook is handed over."] });
        }

        if (request.ExpectedTrialEndsAt is { } expectedEnd && expectedEnd != cook.TrialEndsAt)
        {
            return Changed("trial_changed");
        }

        var before = Snapshot(cook);
        var now = stats.Now;

        // An expired trial restarts from now, a running one gets the days on top.
        cook.TrialEndsAt = (cook.TrialEndsAt is { } end && end > now ? end : now).AddDays(request.Days);
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = user.GetUserId(),
            CookId = cook.Id,
            Action = "cook.extend_trial",
            Entity = "cooks",
            EntityId = cook.Id.ToString(CultureInfo.InvariantCulture),
            Before = before,
            After = Snapshot(cook),
            Reason = $"+{request.Days.ToString(CultureInfo.InvariantCulture)} days",
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return (await GetAsync(id, user, stats, db, urls, cancellationToken)).Result switch
        {
            Ok<CookDetailResponse> ok => ok,
            _ => TypedResults.NotFound(),
        };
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

    private static string Snapshot(Cook cook) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["status"] = SnakeCaseEnum.ToSnakeCase(cook.Status.ToString()),
        ["plan_id"] = cook.PlanId,
        ["source"] = cook.Source,
        ["notes"] = cook.Notes,
        ["trial_ends_at"] = cook.TrialEndsAt,
    });
}
