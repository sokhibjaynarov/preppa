using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Api.Auth;
using Preppa.Api.Billing;
using Preppa.Api.Deadlines;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.MenuPosts;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain;
using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Menus;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Cooks;

/// <summary>A dish or (step 17) a set: exactly one of <paramref name="DishId"/> and <paramref name="SetId"/> (400 <c>item_kind</c>).</summary>
/// <param name="Listed">
/// Dishes only. False: the "Porsiya limitlari" row of a set component (its limit; the price is the catalog's). Null or
/// true: sold on its own.
/// </param>
/// <param name="BonusIds">
/// Cook bonuses (2026-12-16): the row's bonuses in order; null takes the dish's or set's last choice (auto-fill), [] none.
/// Never on a hidden row.
/// </param>
public sealed record MenuItemRequest(long? DishId, long Price, int? PortionLimit, long? SetId = null, bool? Listed = null, List<long>? BonusIds = null);

/// <param name="Deadline">Asia/Tashkent wall time on <paramref name="Date"/>; stored as a UTC instant.</param>
public sealed record MenuRequest(
    DateOnly Date, TimeOnly Deadline, TimeOnly? DeliveryFrom, TimeOnly? DeliveryTo, List<MenuItemRequest>? Items, MenuSellMode? SellMode = null);

/// <param name="PublishAt">Null or past: publish now (status open). Later: scheduled until then.</param>
public sealed record PublishMenuRequest(List<long>? GroupIds, DateTimeOffset? PublishAt);

/// <param name="GroupIds">More groups for a published menu; one that has its post already is skipped.</param>
public sealed record MenuGroupsRequest(List<long>? GroupIds);

public sealed record CopyMenuRequest(DateOnly Date);

/// <param name="Price">Draft or scheduled menus only: after publishing the price is fixed.</param>
/// <param name="PortionLimit">A new limit; never below the portions already sold.</param>
/// <param name="Unlimited">True removes the limit.</param>
/// <param name="SoldOut">The cook's "tugadi" mark.</param>
public sealed record MenuItemPatch(long? Price, int? PortionLimit, bool? Unlimited, bool? SoldOut);

public enum MenuItemKind
{
    Dish,
    Set,
}

/// <summary>One dish of a set row's composition copy, with its count in one set.</summary>
public sealed record MenuSetComponentResponse(long DishId, string Name, int Qty);

/// <param name="Category">Null on a set row.</param>
/// <param name="Listed">False on a hidden portion row of a set component (step 17); true on set rows.</param>
/// <param name="Remaining">Portions left by the shared pool (a set: the least over itself and its dishes); null when unlimited.</param>
/// <param name="SoldOutReason">A sold-out set: <c>set</c> or the name of the dish that ran out.</param>
/// <param name="Archived">
/// The row cannot be sold any more: its dish or set is archived, or its set holds an archived dish
/// (<see cref="CookMenuRows.Sellable"/>, the rule of the publish check).
/// </param>
public sealed record MenuItemResponse(
    long Id,
    long? DishId,
    string Name,
    DishCategory? Category,
    string? PhotoUrl,
    long Price,
    int? PortionLimit,
    int SoldCount,
    bool SoldOut,
    MenuItemKind Kind,
    long? SetId,
    bool Listed,
    List<MenuSetComponentResponse> Components,
    int? Remaining = null,
    string? SoldOutReason = null,
    List<MenuBonusResponse>? Bonuses = null,
    bool Archived = false);

public sealed record MenuPostResponse(long GroupId, string Title, MenuPostStatus Status, string? Error);

public sealed record MenuResponse(
    long Id,
    DateOnly Date,
    DateTimeOffset DeadlineAt,
    DateTimeOffset? DeliveryFrom,
    DateTimeOffset? DeliveryTo,
    MenuStatus Status,
    DateTimeOffset? PublishAt,
    List<MenuItemResponse> Items,
    List<MenuPostResponse> Posts,
    MenuSellMode SellMode);

/// <summary>One row of the menus list: only what the list screen shows (date, deadline, status).</summary>
public sealed record MenuListItem(long Id, DateOnly Date, DateTimeOffset DeadlineAt, MenuStatus Status);

/// <param name="GroupIds">The groups the copied menu was posted to (still linked): the default for publishing.</param>
public sealed record CopiedMenuResponse(MenuResponse Menu, List<long> GroupIds);

/// <summary>
/// Daily menus (SPEC "Oshpaz paneli" 4, "Menyu e'loni"). One menu per day. A draft is edited freely; publishing
/// opens it (or schedules it) and queues one <c>pending</c> <c>menu_posts</c> row per chosen group. After publishing,
/// more groups and dishes can still be added, dishes marked "tugadi", limits changed (never below what is sold); prices
/// are fixed.
/// "Close now" closes the menu at once, as the deadline job would (ledger, summary); before the deadline the
/// cook can also move it 15 minutes later ("+15 daqiqa", step 7).
/// </summary>
public static class CookMenuEndpoints
{
    private const string UniqueViolation = "23505";
    private const string MenuPerDayIndex = "ix_daily_menus_cook_id_date";

    private static readonly GroupBotStatus[] PostableGroups = [GroupBotStatus.Member, GroupBotStatus.Administrator];

    public static IEndpointRouteBuilder MapCookMenuEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook/menus").RequireCookTenant();

        group.MapGet("", ListAsync);
        group.MapGet("{id:long}", async Task<Results<Ok<MenuResponse>, NotFound>> (
            long id, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
            await LoadAsync(db, id, urls, cancellationToken) is { } menu ? TypedResults.Ok(menu) : TypedResults.NotFound());
        group.MapPost("", CreateAsync);
        group.MapPut("{id:long}", UpdateAsync);
        group.MapPost("copy-last", CopyLastAsync);
        group.MapPost("{id:long}/publish", PublishAsync);
        group.MapPost("{id:long}/groups", AddGroupsAsync);
        group.MapPost("{id:long}/items", AddItemAsync);
        group.MapPatch("{id:long}/items/{itemId:long}", PatchItemAsync);
        group.MapDelete("{id:long}/items/{itemId:long}", DeleteItemAsync);
        group.MapPost("{id:long}/close-now", CloseNowAsync);
        group.MapPost("{id:long}/extend-deadline", ExtendDeadlineAsync);
        group.MapGet("{id:long}/summary", SummaryAsync);
        group.MapPost("{id:long}/posts/{groupId:long}/retry", RetryPostAsync);
        return endpoints;
    }

    /// <summary>Menus from <paramref name="from"/> (default: 30 days ago, Tashkent) on, newest first.</summary>
    private static async Task<Ok<List<MenuListItem>>> ListAsync(
        DateOnly? from, PreppaDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var since = from ?? TashkentTime.Today(time.GetUtcNow()).AddDays(-30);
        var menus = await db.DailyMenus.AsNoTracking().Where(menu => menu.Date >= since)
            .OrderByDescending(menu => menu.Date)
            .Select(menu => new MenuListItem(menu.Id, menu.Date, menu.DeadlineAt, menu.Status))
            .Take(100).ToListAsync(cancellationToken);
        return TypedResults.Ok(menus);
    }

    /// <summary>
    /// A new draft. It must sell a dish or a set: with no active dish in the catalog 400 <c>no_dishes</c>, else 400
    /// <c>no_items</c> (spec "Taom yo'q bo'lsa menyu yaratilmaydi"); no empty draft is written.
    /// </summary>
    private static async Task<Results<Created<MenuResponse>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        MenuRequest request, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (Validate(request, time) is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (await ExistingMenuAsync(db, request.Date, exceptId: null, cancellationToken) is { } existing)
        {
            return MenuExists(existing);
        }

        var menu = new DailyMenu { CookId = user.GetCookId(), SellMode = request.SellMode ?? MenuSellMode.Separate };
        ApplyTimes(menu, request.Date, request.Deadline, request.DeliveryFrom, request.DeliveryTo);
        var outcome = await CookMenuRows.PlanAsync(db, menu, menu.SellMode, request.Items ?? [], cancellationToken);
        if (outcome.Errors is { } itemErrors)
        {
            return TypedResults.ValidationProblem(itemErrors);
        }

        if (outcome.Problem is { } problem)
        {
            return problem;
        }

        if (!CookMenuRows.Sells(outcome.Plan!))
        {
            return await CookMenuRows.NothingSoldAsync(db, cancellationToken);
        }

        if (await SaveNewAsync(db, menu, outcome.Plan!, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        return TypedResults.Created($"/api/cook/menus/{menu.Id}", (await LoadAsync(db, menu.Id, urls, cancellationToken))!);
    }

    /// <summary>
    /// A draft or scheduled menu's times and items, replaced whole. It must still sell a dish or a set (400
    /// <c>no_items</c>). A scheduled one opens by itself, so it must stay what it had to be when it was scheduled: a
    /// deadline after its publish time (400 <c>publish_after_deadline</c>) and what its sell mode needs (400
    /// <c>mixed_needs_both</c>). Writes the menu's items, so it takes the menu lock first (<see cref="LockMenuAsync"/>)
    /// and checks the status of the locked row: a publish that opened the menu meanwhile makes it 409
    /// <c>menu_published</c>.
    /// </summary>
    private static async Task<Results<Ok<MenuResponse>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        long id, MenuRequest request, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, TimeProvider time,
        CancellationToken cancellationToken)
    {
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            try
            {
                var menu = await LockMenuAsync(db, id, user.GetCookId(), cancellationToken);
                if (menu is null)
                {
                    return TypedResults.NotFound();
                }

                if (menu.Status is not (MenuStatus.Draft or MenuStatus.Scheduled))
                {
                    return request.SellMode is { } mode && mode != menu.SellMode
                        ? CookProblems.Conflict("mode_locked", "The sell mode is fixed once the menu is published.")
                        : CookProblems.Conflict("menu_published", "A published menu is changed item by item.");
                }

                if (Validate(request, time) is { } errors)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var sellMode = request.SellMode ?? menu.SellMode;
                var outcome = await CookMenuRows.PlanAsync(db, menu, sellMode, request.Items ?? [], cancellationToken, request.Date);
                if (outcome.Errors is { } itemErrors)
                {
                    return TypedResults.ValidationProblem(itemErrors);
                }

                if (outcome.Problem is { } problem)
                {
                    return problem;
                }

                if (await ExistingMenuAsync(db, request.Date, exceptId: menu.Id, cancellationToken) is { } existing)
                {
                    return MenuExists(existing);
                }

                if (!CookMenuRows.Sells(outcome.Plan!))
                {
                    return CookMenuRows.NoItems();
                }

                ApplyTimes(menu, request.Date, request.Deadline, request.DeliveryFrom, request.DeliveryTo);
                if (menu is { Status: MenuStatus.Scheduled, PublishAt: { } publishAt }
                    && CheckPublishTime(publishAt, menu.DeadlineAt) is { } tooLate)
                {
                    return tooLate; // nothing saved yet
                }

                menu.SellMode = sellMode;
                await CookMenuRows.DeleteAllAsync(db, menu, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                await CookMenuRows.SaveAsync(db, outcome.Plan!, cancellationToken);
                if (menu.Status == MenuStatus.Scheduled
                    && await CookMenuRows.CheckPublishableAsync(db, menu, cancellationToken) is { } notPublishable)
                {
                    return notPublishable;
                }

                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException error) when (IsMenuPerDayViolation(error))
            {
                return CookProblems.Conflict("menu_exists", "There is already a menu for this day.");
            }
            catch (Exception error) when (IsLockTimeout(error))
            {
                return MenuBusy();
            }
        }

        return TypedResults.Ok((await LoadAsync(db, id, urls, cancellationToken))!);
    }

    /// <summary>
    /// A new draft for <see cref="CopyMenuRequest.Date"/> from the cook's latest earlier menu that was not cancelled:
    /// its dishes (archived ones skipped) with their prices and limits, the same wall-clock deadline and delivery
    /// times; nothing sold and nothing marked "tugadi".
    /// </summary>
    private static async Task<Results<Ok<CopiedMenuResponse>, ValidationProblem, ProblemHttpResult>> CopyLastAsync(
        CopyMenuRequest request, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (request.Date < TashkentTime.Today(time.GetUtcNow()))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["date"] = ["Today or later."] });
        }

        var source = await db.DailyMenus.AsNoTracking()
            .Where(menu => menu.Date < request.Date && menu.Status != MenuStatus.Cancelled)
            .OrderByDescending(menu => menu.Date)
            .FirstOrDefaultAsync(cancellationToken);
        if (source is null)
        {
            return CookProblems.NotFound("no_previous_menu", "There is no earlier menu to copy.");
        }

        if (await ExistingMenuAsync(db, request.Date, exceptId: null, cancellationToken) is { } existing)
        {
            return MenuExists(existing);
        }

        var items = await CopiedItemsAsync(db, source.Id, cancellationToken);
        var groupIds = await db.MenuPosts.AsNoTracking()
            .Where(post => post.MenuId == source.Id)
            .Join(db.TgGroups.Where(group => PostableGroups.Contains(group.BotStatus)), post => post.GroupId, group => group.Id, (post, _) => post.GroupId)
            .OrderBy(id => id)
            .ToListAsync(cancellationToken);

        var menu = new DailyMenu { CookId = user.GetCookId(), SellMode = source.SellMode };
        ApplyTimes(
            menu,
            request.Date,
            TashkentTime.TimeOfDay(source.DeadlineAt),
            source.DeliveryFrom is { } from ? TashkentTime.TimeOfDay(from) : null,
            source.DeliveryTo is { } to ? TashkentTime.TimeOfDay(to) : null);
        var outcome = await CookMenuRows.PlanAsync(db, menu, menu.SellMode, items, cancellationToken);
        if (outcome.Errors is { } copyErrors)
        {
            return TypedResults.ValidationProblem(copyErrors);
        }

        if (outcome.Problem is { } copyProblem)
        {
            return copyProblem;
        }

        if (!CookMenuRows.Sells(outcome.Plan!))
        {
            return await CookMenuRows.NothingSoldAsync(db, cancellationToken);
        }

        if (await SaveNewAsync(db, menu, outcome.Plan!, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        return TypedResults.Ok(new CopiedMenuResponse((await LoadAsync(db, menu.Id, urls, cancellationToken))!, groupIds));
    }

    /// <summary>
    /// The copy's item requests (step 17): sets with their menu price and limit, dishes sold on their own, the hidden
    /// component rows with their limits. An archived dish, an archived set and a set with an archived dish drop out; the
    /// copy takes each set's current catalog composition. A copy left with nothing to sell is refused (400 <c>no_items</c>,
    /// or <c>no_dishes</c> with no active dish); one that sells something but not what its mode needs stays a draft and
    /// the publish check stops it.
    /// </summary>
    private static async Task<List<MenuItemRequest>> CopiedItemsAsync(PreppaDbContext db, long sourceMenuId, CancellationToken cancellationToken)
    {
        var rows = await ItemsQuery(db).Where(row => row.Item.MenuId == sourceMenuId).OrderBy(row => row.Item.Id).ToListAsync(cancellationToken);
        var bonuses = await MenuBonuses.LinksAsync(db, [.. rows.Select(row => row.Item.Id)], activeOnly: true, cancellationToken);
        var setIds = rows.Where(row => row.Set is { Archived: false }).Select(row => row.Set!.Id).ToList();
        var compositions = await CookMenuRows.CatalogCompositionsAsync(db, setIds, cancellationToken);
        var usable = compositions.Where(pair => pair.Value.Count > 0 && pair.Value.All(component => !component.Archived)).Select(pair => pair.Key).ToHashSet();
        return rows
            .Where(row => row.Set is null ? row.Dish is { Archived: false } : usable.Contains(row.Set.Id))
            .Select(row => row.Set is not null
                ? new MenuItemRequest(null, row.Item.Price, row.Item.PortionLimit, SetId: row.Set.Id, BonusIds: [.. bonuses[row.Item.Id].Select(bonus => bonus.Id)])
                : new MenuItemRequest(
                    row.Item.DishId, row.Item.Price, row.Item.PortionLimit, Listed: row.Item.Listed ? null : false,
                    BonusIds: row.Item.Listed ? [.. bonuses[row.Item.Id].Select(bonus => bonus.Id)] : null))
            .ToList();
    }

    private static async Task<Results<Ok<MenuResponse>, NotFound, ProblemHttpResult>> PublishAsync(
        long id, PublishMenuRequest request, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, TimeProvider time,
        MenuPostSignal postSignal, PlatformAlerts alerts, AfterCommit afterCommit, CancellationToken cancellationToken)
    {
        var cookId = user.GetCookId();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The cook first (FOR SHARE): an owner's suspend in progress holds the cook FOR UPDATE, so the publish waits
        // and sees the new status. Then the menu: raw SQL bypasses the tenant filter, so it carries cook_id itself;
        // two publishes of one menu run one at a time.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM cooks WHERE id = {cookId} FOR SHARE", cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM daily_menus WHERE id = {id} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        var menu = await db.DailyMenus.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (menu is null)
        {
            return TypedResults.NotFound();
        }

        if (menu.Status != MenuStatus.Draft)
        {
            return CookProblems.Conflict("menu_already_published", "The menu is already published.");
        }

        if (await CheckSuspendedAsync(db, cookId, cancellationToken) is { } suspended)
        {
            return suspended;
        }

        var now = time.GetUtcNow();
        if (menu.DeadlineAt <= now)
        {
            return CookProblems.Conflict("deadline_passed", "The order deadline has already passed.");
        }

        // Archived dishes, sets and bonuses still on the draft go now; a refusal below takes nothing off (no commit).
        if (await CookMenuRows.PrepareToPublishAsync(db, menu, cancellationToken) is { } notPublishable)
        {
            return notPublishable;
        }

        var groupIds = (request.GroupIds ?? []).Distinct().ToList();
        if (!await ArePostableAsync(db, groupIds, cancellationToken))
        {
            return InvalidGroups();
        }

        if (request.PublishAt is { } publishAt && publishAt > now)
        {
            if (CheckPublishTime(publishAt, menu.DeadlineAt) is { } tooLate)
            {
                return tooLate;
            }

            menu.Status = MenuStatus.Scheduled;
            menu.PublishAt = publishAt.ToUniversalTime(); // timestamptz takes UTC only; clients send +05:00
        }
        else
        {
            menu.Status = MenuStatus.Open;
            menu.PublishAt = now;
        }

        db.MenuPosts.AddRange(groupIds.Select(groupId => new MenuPost { CookId = cookId, MenuId = menu.Id, GroupId = groupId }));
        db.Events.Add(new AnalyticsEvent
        {
            CookId = cookId,
            UserId = user.GetUserId(),
            Type = EventType.MenuPublished,
            Payload = new JsonObject { ["menu_id"] = menu.Id, ["groups"] = groupIds.Count }.ToJsonString(),
        });
        await ChurnedCookAlert.QueueAsync(db, alerts, cookId, now, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        afterCommit.Run();
        postSignal.Notify(); // after the commit: the publisher finds the new pending posts at once
        return TypedResults.Ok((await LoadAsync(db, menu.Id, urls, cancellationToken))!);
    }

    /// <summary>
    /// A published menu goes to more groups: a <c>pending</c> post for each chosen group that has none for this menu yet, so
    /// a repeat adds nothing. An open menu's post is sent at once, a scheduled one's when the menu opens. The same locks as
    /// a publish: the cook FOR SHARE (a suspend in progress, which drops a scheduled menu's posts, ends first), then the
    /// menu FOR UPDATE (a close, a scheduled opening and another request like this run wholly before or after).
    /// </summary>
    private static async Task<Results<Ok<MenuResponse>, NotFound, ProblemHttpResult>> AddGroupsAsync(
        long id, MenuGroupsRequest request, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, TimeProvider time,
        MenuPostSignal postSignal, CancellationToken cancellationToken)
    {
        var cookId = user.GetCookId();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM cooks WHERE id = {cookId} FOR SHARE", cancellationToken);
            var menu = await LockMenuAsync(db, id, cookId, cancellationToken);
            if (menu is null)
            {
                return TypedResults.NotFound();
            }

            if (await CheckSuspendedAsync(db, cookId, cancellationToken) is { } suspended)
            {
                return suspended;
            }

            if (menu.Status is not (MenuStatus.Open or MenuStatus.Scheduled) || menu.DeadlineAt <= time.GetUtcNow())
            {
                return CookProblems.Conflict("menu_closed", "Orders for this menu are closed.");
            }

            var groupIds = (request.GroupIds ?? []).Distinct().ToList();
            if (groupIds.Count == 0 || !await ArePostableAsync(db, groupIds, cancellationToken))
            {
                return InvalidGroups();
            }

            var posted = await db.MenuPosts.Where(post => post.MenuId == id).Select(post => post.GroupId).ToListAsync(cancellationToken);
            db.MenuPosts.AddRange(groupIds.Except(posted).Select(groupId => new MenuPost { CookId = cookId, MenuId = id, GroupId = groupId }));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception error) when (IsLockTimeout(error))
        {
            return MenuBusy();
        }

        postSignal.Notify(); // after the commit, as a publish
        return TypedResults.Ok((await LoadAsync(db, id, urls, cancellationToken))!);
    }

    /// <summary>A suspended cook keeps the data but sends no menu to groups (SPEC "Oshpaz holatlari").</summary>
    private static async Task<ProblemHttpResult?> CheckSuspendedAsync(PreppaDbContext db, long cookId, CancellationToken cancellationToken) =>
        await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(
            cook => cook.Id == cookId && cook.Status == CookStatus.Suspended, cancellationToken)
            ? CookProblems.Conflict("cook_suspended", "The account is suspended: new menus cannot be published.")
            : null;

    /// <summary>Every one of the groups is the cook's and still has the bot.</summary>
    private static async Task<bool> ArePostableAsync(PreppaDbContext db, List<long> groupIds, CancellationToken cancellationToken) =>
        await db.TgGroups.CountAsync(group => groupIds.Contains(group.Id) && PostableGroups.Contains(group.BotStatus), cancellationToken) == groupIds.Count;

    private static ProblemHttpResult InvalidGroups() =>
        CookProblems.BadRequest("invalid_groups", "Every group must be linked and still have the bot.");

    /// <summary>
    /// "Qayta yuborish": a failed post of a menu still taking orders goes back to pending, its attempts reset
    /// (SPEC "Menyu posti"). Only failed posts: a posted one is never sent twice.
    /// </summary>
    private static async Task<Results<Ok<MenuResponse>, NotFound, ProblemHttpResult>> RetryPostAsync(
        long id, long groupId, PreppaDbContext db, ImageUrls urls, TimeProvider time, MenuPostSignal postSignal,
        CancellationToken cancellationToken)
    {
        var menu = await db.DailyMenus.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        var post = menu is null
            ? null
            : await db.MenuPosts.FirstOrDefaultAsync(row => row.MenuId == id && row.GroupId == groupId, cancellationToken);
        if (menu is null || post is null)
        {
            return TypedResults.NotFound();
        }

        if (post.Status != MenuPostStatus.Failed)
        {
            return CookProblems.Conflict("post_not_failed", "Only a failed post is sent again.");
        }

        if (menu.Status is not (MenuStatus.Open or MenuStatus.Scheduled) || menu.DeadlineAt <= time.GetUtcNow())
        {
            return CookProblems.Conflict("menu_closed", "Orders for this menu are closed.");
        }

        post.Status = MenuPostStatus.Pending;
        post.Attempts = 0;
        post.NextAttemptAt = null;
        post.Error = null;
        await db.SaveChangesAsync(cancellationToken);
        postSignal.Notify();
        return TypedResults.Ok((await LoadAsync(db, menu.Id, urls, cancellationToken))!);
    }

    private static async Task<Results<Ok<MenuItemResponse>, NotFound, ValidationProblem, ProblemHttpResult>> AddItemAsync(
        long id, MenuItemRequest request, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, TimeProvider time,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var menu = await LockMenuAsync(db, id, user.GetCookId(), cancellationToken);
            if (menu is null)
            {
                return TypedResults.NotFound();
            }

            if (!IsChangeable(menu, time.GetUtcNow()))
            {
                return CookProblems.Conflict("menu_closed", "Orders for this menu are closed.");
            }

            if (CookMenuRows.CheckKinds(menu.SellMode, [request]) is { } kindProblem)
            {
                return kindProblem;
            }

            if (request.Listed == false)
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["listed"] = ["A hidden portion row comes only with a set."],
                });
            }

            var result = CookMenuRows.IsSet(request)
                ? await AddSetAsync(db, menu, request, cancellationToken)
                : await AddDishAsync(db, menu, request, cancellationToken);
            if (result.Errors is { } errors)
            {
                return TypedResults.ValidationProblem(errors);
            }

            if (result.Problem is { } problem)
            {
                return problem;
            }

            var added = await LoadItemAsync(db, result.ItemId, urls, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return TypedResults.Ok(added);
        }
        catch (Exception error) when (IsLockTimeout(error))
        {
            return MenuBusy();
        }
    }

    private sealed record AddResult(long ItemId, Dictionary<string, string[]>? Errors = null, ProblemHttpResult? Problem = null);

    /// <summary>
    /// A set added to a menu (draft or after publishing, step 17): its row, its composition copy, and a hidden row for each
    /// component dish that has no row on this menu yet (nothing has sold it, so it starts at 0).
    /// </summary>
    private static async Task<AddResult> AddSetAsync(PreppaDbContext db, DailyMenu menu, MenuItemRequest request, CancellationToken cancellationToken)
    {
        var outcome = await CookMenuRows.PlanAsync(db, menu, menu.SellMode, [request], cancellationToken);
        if (outcome.Plan is null)
        {
            return new AddResult(0, outcome.Errors, outcome.Problem);
        }

        if (await db.DailyMenuItems.AnyAsync(item => item.MenuId == menu.Id && item.SetId == request.SetId, cancellationToken))
        {
            return new AddResult(0, Problem: CookProblems.Conflict("set_on_menu", "This set is already on the menu."));
        }

        var existingDishes = await db.DailyMenuItems.Where(item => item.MenuId == menu.Id && item.DishId != null)
            .Select(item => item.DishId!.Value).ToListAsync(cancellationToken);
        var plan = outcome.Plan with { Rows = outcome.Plan.Rows.Where(row => row.DishId is null || !existingDishes.Contains(row.DishId.Value)).ToList() };
        await CookMenuRows.SaveAsync(db, plan, cancellationToken);
        return new AddResult(plan.Rows.Single(row => row.SetId == request.SetId).Id);
    }

    /// <summary>
    /// A dish sold on its own. One with a hidden component row (a <c>mixed</c> menu) is promoted in place, never
    /// duplicated: the sold count stays; after publishing the price stays too and a new limit is never below what is sold.
    /// </summary>
    private static async Task<AddResult> AddDishAsync(PreppaDbContext db, DailyMenu menu, MenuItemRequest request, CancellationToken cancellationToken)
    {
        if (await ValidateItemsAsync([request], db, cancellationToken) is { } errors)
        {
            return new AddResult(0, errors);
        }

        if (MenuBonuses.FieldError([request]) is { } bonusError)
        {
            return new AddResult(0, new Dictionary<string, string[]> { ["bonusIds"] = [bonusError] });
        }

        if (await MenuBonuses.CheckIdsAsync(db, [request], new HashSet<long>(), cancellationToken) is { } bonusProblem)
        {
            return new AddResult(0, Problem: bonusProblem);
        }

        var existing = await db.DailyMenuItems.FirstOrDefaultAsync(item => item.MenuId == menu.Id && item.DishId == request.DishId, cancellationToken);
        if (existing is { Listed: true })
        {
            return new AddResult(0, Problem: CookProblems.Conflict("dish_on_menu", "This dish is already on the menu."));
        }

        // Cook bonuses: the cook's choice, else the dish's last one (auto-fill), even after publishing (a new row).
        var bonusIds = request.BonusIds
            ?? (await MenuBonuses.DefaultsAsync(db, menu.Date, cancellationToken)).Dishes.GetValueOrDefault(request.DishId!.Value)
            ?? [];
        if (existing is null)
        {
            var row = CookMenuRows.NewRow(menu, null, request.DishId, request.Price, request.PortionLimit, listedRow: true);
            db.DailyMenuItems.Add(row);
            await db.SaveChangesAsync(cancellationToken);
            db.MenuItemBonuses.AddRange(MenuBonuses.NewLinks(row, bonusIds));
            await db.SaveChangesAsync(cancellationToken);
            return new AddResult(row.Id);
        }

        if (menu.Status is MenuStatus.Draft or MenuStatus.Scheduled)
        {
            existing.Price = request.Price;
            existing.PortionLimit = request.PortionLimit;
        }
        else if (request.PortionLimit is int limit)
        {
            // Atomic against orders taking portions at the same moment: never below what is sold.
            var changed = await db.Database.ExecuteSqlAsync(
                $"""
                UPDATE daily_menu_items SET portion_limit = {limit}
                WHERE id = {existing.Id} AND cook_id = {menu.CookId} AND sold_count <= {limit}
                """,
                cancellationToken);
            if (changed == 0)
            {
                return new AddResult(0, Problem: CookProblems.Conflict("limit_below_sold", "The limit cannot be lower than the portions already sold."));
            }

            await db.Entry(existing).ReloadAsync(cancellationToken);
        }

        existing.Listed = true;
        db.MenuItemBonuses.AddRange(MenuBonuses.NewLinks(existing, bonusIds));
        await db.SaveChangesAsync(cancellationToken);
        return new AddResult(existing.Id);
    }


    private static async Task<Results<Ok<MenuItemResponse>, NotFound, ValidationProblem, ProblemHttpResult>> PatchItemAsync(
        long id, long itemId, MenuItemPatch request, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls,
        CancellationToken cancellationToken)
    {
        var cookId = user.GetCookId();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var menu = await LockMenuAsync(db, id, cookId, cancellationToken);
            var item = menu is null
                ? null
                : await db.DailyMenuItems.AsNoTracking().FirstOrDefaultAsync(row => row.Id == itemId && row.MenuId == menu.Id, cancellationToken);
            if (menu is null || item is null)
            {
                return TypedResults.NotFound();
            }

            if (menu.Status is not (MenuStatus.Draft or MenuStatus.Scheduled or MenuStatus.Open))
            {
                return CookProblems.Conflict("menu_closed", "Orders for this menu are closed.");
            }

            var errors = new Dictionary<string, string[]>();
            if (request.Price is < 0 or > CookDishEndpoints.MaxPrice)
            {
                errors["price"] = [$"0–{CookDishEndpoints.MaxPrice} so'm."];
            }
            else if (item.SetId is not null && request.Price is 0)
            {
                // The same floor as a set's catalog price and a menu write (SPEC "Set katalogi").
                errors["price"] = [$"A set costs 1–{CookDishEndpoints.MaxPrice} so'm."];
            }

            if (request.PortionLimit is < 1 or > CookDishEndpoints.MaxLimit)
            {
                errors["portionLimit"] = [$"1–{CookDishEndpoints.MaxLimit}."];
            }

            if (errors.Count > 0)
            {
                return TypedResults.ValidationProblem(errors);
            }

            if (request.Price is long price && price != item.Price)
            {
                // A hidden component row keeps the catalog price it was written with (step 17).
                if (item is { DishId: not null, Listed: false })
                {
                    return CookProblems.Conflict("price_locked", "A hidden portion row has no price of its own.");
                }

                // The status was read under the menu lock: a publish either committed before it (open: refused) or
                // waits for this transaction and publishes the new price.
                if (menu.Status == MenuStatus.Open)
                {
                    return CookProblems.Conflict("price_locked", "Prices are fixed once the menu is published.");
                }

                await db.DailyMenuItems.Where(row => row.Id == item.Id)
                    .ExecuteUpdateAsync(set => set.SetProperty(row => row.Price, price), cancellationToken);
            }

            if (request.Unlimited == true)
            {
                await db.DailyMenuItems.Where(row => row.Id == item.Id)
                    .ExecuteUpdateAsync(set => set.SetProperty(row => row.PortionLimit, (int?)null), cancellationToken);
            }
            else if (request.PortionLimit is int limit)
            {
                // Atomic against orders taking portions at the same moment: never below what is sold.
                var changed = await db.Database.ExecuteSqlAsync(
                    $"""
                    UPDATE daily_menu_items SET portion_limit = {limit}
                    WHERE id = {item.Id} AND cook_id = {cookId} AND sold_count <= {limit}
                    """,
                    cancellationToken);
                if (changed == 0)
                {
                    return CookProblems.Conflict("limit_below_sold", "The limit cannot be lower than the portions already sold.");
                }
            }

            if (request.SoldOut is bool soldOut)
            {
                await db.DailyMenuItems.Where(row => row.Id == item.Id)
                    .ExecuteUpdateAsync(set => set.SetProperty(row => row.SoldOut, soldOut), cancellationToken);
            }

            var patched = await LoadItemAsync(db, item.Id, urls, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return TypedResults.Ok(patched);
        }
        catch (Exception error) when (IsLockTimeout(error))
        {
            return MenuBusy();
        }
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> DeleteItemAsync(
        long id, long itemId, ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var menu = await LockMenuAsync(db, id, user.GetCookId(), cancellationToken);
            var item = menu is null
                ? null
                : await db.DailyMenuItems.FirstOrDefaultAsync(row => row.Id == itemId && row.MenuId == menu.Id, cancellationToken);
            if (menu is null || item is null)
            {
                return TypedResults.NotFound();
            }

            if (menu.Status is not (MenuStatus.Draft or MenuStatus.Scheduled))
            {
                return CookProblems.Conflict("menu_published", "After publishing, mark the dish \"tugadi\" instead.");
            }

            if (await CookMenuRows.RemoveRowAsync(db, menu, item, cancellationToken) is { } problem)
            {
                return problem;
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return TypedResults.NoContent();
        }
        catch (Exception error) when (IsLockTimeout(error))
        {
            return MenuBusy();
        }
    }

    /// <summary>
    /// The first step of every write to a menu's items (add, change, delete, the draft's PUT), inside the write's
    /// transaction: the menu row FOR UPDATE, then the menu read under that lock. A publish (cook FOR SHARE, menu FOR
    /// UPDATE), a close, or an order (menu FOR SHARE, then items) runs wholly before or after the write, and the status
    /// the write checks is current. No item or order row is locked before the menu. Adding groups takes it too, after the
    /// cook. The wait is bounded by
    /// <c>lock_timeout</c>: a lock held longer ends the write with <see cref="PostgresErrorCodes.LockNotAvailable"/>,
    /// answered as 409 <c>menu_busy</c> (<see cref="IsLockTimeout"/>). Raw SQL bypasses the tenant filter, so it
    /// carries cook_id itself. The menu comes back tracked and is read only here, so a caller that changes it (the PUT)
    /// saves the locked row, never an earlier read.
    /// </summary>
    private static async Task<DailyMenu?> LockMenuAsync(PreppaDbContext db, long id, long cookId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'", cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM daily_menus WHERE id = {id} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        return await db.DailyMenus.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
    }

    /// <summary>A lock wait over <c>lock_timeout</c>: thrown by raw SQL as is, by SaveChanges inside a DbUpdateException.</summary>
    private static bool IsLockTimeout(Exception error) =>
        (error as PostgresException ?? error.InnerException as PostgresException) is { SqlState: PostgresErrorCodes.LockNotAvailable };

    private static ProblemHttpResult MenuBusy() =>
        CookProblems.Conflict("menu_busy", "The menu is being changed right now: try again in a few seconds.");

    /// <summary>
    /// "Qabulni hozir yopish": the deadline becomes now, so the server stops accepting orders at once. The UPDATE waits
    /// for orders in flight (they hold the menu FOR SHARE). Closing the day (ledger, summary) is step 7.
    /// </summary>
    /// <summary>
    /// "Qabulni hozir yopish": the deadline becomes now and the menu closes in this request, exactly as the deadline
    /// job closes it (<see cref="MenuCloser"/>), so the summary comes at once.
    /// </summary>
    private static async Task<Results<Ok<MenuResponse>, NotFound, ProblemHttpResult>> CloseNowAsync(
        long id, PreppaDbContext db, ImageUrls urls, MenuCloser closer, CookNotifications notifications, AfterCommit afterCommit,
        MenuPostUpdateSignal postSignal, CancellationToken cancellationToken)
    {
        var (result, _) = await closer.CloseNowAsync(
            id, (closed, ct) => notifications.SummaryAsync(closed.MenuId, closed.CookId, ct), cancellationToken);
        switch (result)
        {
            case CloseNowResult.NotFound:
                return TypedResults.NotFound();
            case CloseNowResult.NotOpen:
                return CookProblems.Conflict("not_open", "The menu is not taking orders.");
        }

        afterCommit.Run();
        postSignal.Notify();
        return TypedResults.Ok((await LoadAsync(db, id, urls, cancellationToken))!);
    }

    public static readonly TimeSpan DeadlineExtension = TimeSpan.FromMinutes(15);

    /// <summary>
    /// "+15 daqiqa" on the "Bugun" screen (SPEC "Qoidalar", step 7): only while the menu is open and its deadline has
    /// not passed. The menu is locked FOR UPDATE, so the deadline job cannot close it in between.
    /// </summary>
    private static async Task<Results<Ok<MenuResponse>, NotFound, ProblemHttpResult>> ExtendDeadlineAsync(
        long id, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, TimeProvider time, CancellationToken cancellationToken)
    {
        var cookId = user.GetCookId();
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM daily_menus WHERE id = {id} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
            var menu = await db.DailyMenus.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (menu is null)
            {
                return TypedResults.NotFound();
            }

            if (menu.Status != MenuStatus.Open || menu.DeadlineAt <= time.GetUtcNow())
            {
                return CookProblems.Conflict("not_open", "The menu is not taking orders.");
            }

            menu.DeadlineAt += DeadlineExtension;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return TypedResults.Ok((await LoadAsync(db, id, urls, cancellationToken))!);
    }

    /// <summary>The three lists of the deadline summary (final after the close, else the current state).</summary>
    private static async Task<Results<Ok<MenuSummaryResponse>, NotFound>> SummaryAsync(
        long id, ClaimsPrincipal user, PreppaDbContext db, DeadlineSummary summary, CookViewer viewer, CancellationToken cancellationToken)
    {
        if (!await db.DailyMenus.AnyAsync(menu => menu.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(MenuSummaryResponse.From(await summary.LoadAsync(id, user.GetCookId(), cancellationToken), viewer));
    }

    private static bool IsChangeable(DailyMenu menu, DateTimeOffset now) =>
        menu.Status is MenuStatus.Draft or MenuStatus.Scheduled
        || (menu.Status == MenuStatus.Open && menu.DeadlineAt > now);

    /// <summary>A scheduled menu opens while it still takes orders: checked when it is scheduled and when its times are edited.</summary>
    private static ProblemHttpResult? CheckPublishTime(DateTimeOffset publishAt, DateTimeOffset deadlineAt) =>
        publishAt >= deadlineAt ? CookProblems.BadRequest("publish_after_deadline", "Publish before the order deadline.") : null;

    /// <summary>The menu's own fields; its items are checked by <see cref="CookMenuRows.PlanAsync"/>.</summary>
    private static Dictionary<string, string[]>? Validate(MenuRequest request, TimeProvider time)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Date < TashkentTime.Today(time.GetUtcNow()))
        {
            errors["date"] = ["Today or later."];
        }

        if (request.DeliveryFrom is { } from && request.DeliveryTo is { } to && from > to)
        {
            errors["deliveryFrom"] = ["Delivery starts before it ends."];
        }

        return errors.Count > 0 ? errors : null;
    }

    private static async Task<Dictionary<string, string[]>?> ValidateItemsAsync(
        IReadOnlyList<MenuItemRequest> items, PreppaDbContext db, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var dishIds = items.Select(item => item.DishId!.Value).ToList();
        if (dishIds.Distinct().Count() != dishIds.Count)
        {
            errors["items"] = ["A dish appears twice."];
        }

        // A plain tenant query: another cook's dish is not found.
        var known = await db.Dishes.CountAsync(dish => dishIds.Contains(dish.Id) && !dish.Archived, cancellationToken);
        if (known != dishIds.Distinct().Count())
        {
            errors["items.dishId"] = ["Unknown or archived dish."];
        }

        if (items.Any(item => item.Price is < 0 or > CookDishEndpoints.MaxPrice))
        {
            errors["items.price"] = [$"0–{CookDishEndpoints.MaxPrice} so'm."];
        }

        if (items.Any(item => item.PortionLimit is < 1 or > CookDishEndpoints.MaxLimit))
        {
            errors["items.portionLimit"] = [$"Empty (no limit) or 1–{CookDishEndpoints.MaxLimit}."];
        }

        return errors.Count > 0 ? errors : null;
    }

    private static void ApplyTimes(DailyMenu menu, DateOnly date, TimeOnly deadline, TimeOnly? deliveryFrom, TimeOnly? deliveryTo)
    {
        menu.Date = date;
        menu.DeadlineAt = TashkentTime.At(date, deadline);
        menu.DeliveryFrom = deliveryFrom is { } from ? TashkentTime.At(date, from) : null;
        menu.DeliveryTo = deliveryTo is { } to ? TashkentTime.At(date, to) : null;
    }

    /// <summary>Inserts the menu and its items in one transaction; a parallel menu for the same day is a 409.</summary>
    private static async Task<ProblemHttpResult?> SaveNewAsync(
        PreppaDbContext db, DailyMenu menu, CookMenuRows.Plan plan, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            db.DailyMenus.Add(menu);
            await db.SaveChangesAsync(cancellationToken);
            foreach (var row in plan.Rows)
            {
                row.MenuId = menu.Id;
            }

            await CookMenuRows.SaveAsync(db, plan, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException error) when (IsMenuPerDayViolation(error))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            var existing = await ExistingMenuAsync(db, menu.Date, exceptId: null, cancellationToken);
            return MenuExists(existing ?? 0);
        }
    }

    private static bool IsMenuPerDayViolation(DbUpdateException error) =>
        error.InnerException is PostgresException { SqlState: UniqueViolation, ConstraintName: MenuPerDayIndex };

    private static Task<long?> ExistingMenuAsync(PreppaDbContext db, DateOnly date, long? exceptId, CancellationToken cancellationToken) =>
        db.DailyMenus.Where(menu => menu.Date == date && menu.Status != MenuStatus.Cancelled && menu.Id != exceptId)
            .Select(menu => (long?)menu.Id)
            .FirstOrDefaultAsync(cancellationToken);

    private static ProblemHttpResult MenuExists(long existingMenuId) =>
        CookProblems.Conflict("menu_exists", "There is already a menu for this day.", ("existingMenuId", existingMenuId));

    internal static async Task<MenuResponse?> LoadAsync(PreppaDbContext db, long id, ImageUrls urls, CancellationToken cancellationToken)
    {
        var menu = await db.DailyMenus.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (menu is null)
        {
            return null;
        }

        // Sets first, then dishes by category.
        var items = await ItemsQuery(db).Where(row => row.Item.MenuId == id)
            .OrderBy(row => row.Item.SetId == null).ThenBy(row => row.Dish!.Category).ThenBy(row => row.Item.Id)
            .ToListAsync(cancellationToken);
        var components = await ComponentsAsync(db, items.Where(row => row.Set is not null).Select(row => row.Item.Id).ToList(), cancellationToken);
        var bonuses = await MenuBonuses.LinksAsync(db, [.. items.Select(row => row.Item.Id)], activeOnly: false, cancellationToken);
        var pool = await MenuPool.LoadAsync(db, id, cancellationToken);
        var sellable = await SellableRowIdsAsync(db, db.DailyMenuItems.Where(item => item.MenuId == id), cancellationToken);
        var posts = await db.MenuPosts.AsNoTracking().Where(post => post.MenuId == id)
            .Join(db.TgGroups, post => post.GroupId, group => group.Id, (post, group) => new { post, group.Title })
            .OrderBy(row => row.post.GroupId)
            .Select(row => new MenuPostResponse(row.post.GroupId, row.Title, row.post.Status, row.post.Error))
            .ToListAsync(cancellationToken);

        return new MenuResponse(
            menu.Id, menu.Date, menu.DeadlineAt, menu.DeliveryFrom, menu.DeliveryTo, menu.Status, menu.PublishAt,
            items.Select(row => ToResponse(row, components, bonuses, urls, pool.State(row.Item.Id), !sellable.Contains(row.Item.Id))).ToList(),
            posts, menu.SellMode);
    }

    private static async Task<MenuItemResponse> LoadItemAsync(PreppaDbContext db, long itemId, ImageUrls urls, CancellationToken cancellationToken)
    {
        var row = await ItemsQuery(db).SingleAsync(row => row.Item.Id == itemId, cancellationToken);
        var components = await ComponentsAsync(db, row.Set is null ? [] : [row.Item.Id], cancellationToken);
        var bonuses = await MenuBonuses.LinksAsync(db, [row.Item.Id], activeOnly: false, cancellationToken);
        var pool = await MenuPool.LoadAsync(db, row.Item.MenuId, cancellationToken);
        var sellable = await SellableRowIdsAsync(db, db.DailyMenuItems.Where(item => item.Id == itemId), cancellationToken);
        return ToResponse(row, components, bonuses, urls, pool.State(row.Item.Id), !sellable.Contains(itemId));
    }

    /// <summary>The ids of the given rows that can still be sold (<see cref="CookMenuRows.Sellable"/>).</summary>
    private static async Task<HashSet<long>> SellableRowIdsAsync(
        PreppaDbContext db, IQueryable<DailyMenuItem> rows, CancellationToken cancellationToken) =>
        (await rows.Where(CookMenuRows.Sellable(db)).Select(item => item.Id).ToListAsync(cancellationToken)).ToHashSet();

    /// <summary>
    /// Every row with its dish or (step 17) its set: two left joins, since <c>dish_id</c> is null on a set row and an
    /// inner join would silently drop it.
    /// </summary>
    private static IQueryable<ItemRow> ItemsQuery(PreppaDbContext db) =>
        from item in db.DailyMenuItems.AsNoTracking()
        join dish in db.Dishes.AsNoTracking() on item.DishId equals (long?)dish.Id into dishes
        from dish in dishes.DefaultIfEmpty()
        join set in db.DishSets.AsNoTracking() on item.SetId equals (long?)set.Id into sets
        from set in sets.DefaultIfEmpty()
        select new ItemRow { Item = item, Dish = dish, Set = set };

    /// <summary>The composition copies of the given set rows, by row id, in composition order.</summary>
    internal static async Task<ILookup<long, MenuSetComponentResponse>> ComponentsAsync(
        PreppaDbContext db, IReadOnlyCollection<long> setRowIds, CancellationToken cancellationToken)
    {
        if (setRowIds.Count == 0)
        {
            return Array.Empty<(long, MenuSetComponentResponse)>().ToLookup(pair => pair.Item1, pair => pair.Item2);
        }

        var rows = await db.DailyMenuSetItems.AsNoTracking()
            .Where(component => setRowIds.Contains(component.MenuItemId))
            .Join(db.Dishes.AsNoTracking(), component => component.DishId, dish => dish.Id, (component, dish) => new { component.Id, component.MenuItemId, component.DishId, dish.Name, component.Qty })
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);
        return rows.ToLookup(row => row.MenuItemId, row => new MenuSetComponentResponse(row.DishId, row.Name, row.Qty));
    }

    private static MenuItemResponse ToResponse(
        ItemRow row,
        ILookup<long, MenuSetComponentResponse> components,
        ILookup<long, MenuBonusResponse> bonuses,
        ImageUrls urls,
        PoolState state,
        bool archived) => new(
        row.Item.Id,
        row.Item.DishId,
        row.Dish?.Name ?? row.Set!.Name,
        row.Dish?.Category,
        urls.For(row.Dish?.PhotoKey ?? row.Set?.PhotoKey),
        row.Item.Price,
        row.Item.PortionLimit,
        row.Item.SoldCount,
        row.Item.SoldOut,
        row.Set is null ? MenuItemKind.Dish : MenuItemKind.Set,
        row.Item.SetId,
        row.Item.Listed,
        components[row.Item.Id].ToList(),
        state.Remaining,
        state.Reason,
        [.. bonuses[row.Item.Id]],
        archived);

    /// <summary>A member-init projection (not a positional record), so EF can still filter and order on it.</summary>
    private sealed class ItemRow
    {
        public required DailyMenuItem Item { get; init; }

        public Dish? Dish { get; init; }

        public DishSet? Set { get; init; }
    }
}
