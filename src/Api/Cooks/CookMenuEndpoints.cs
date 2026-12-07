using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Deadlines;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.MenuPosts;
using Oshpazim.Domain;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Menus;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Cooks;

public sealed record MenuItemRequest(long DishId, long Price, int? PortionLimit);

/// <param name="Deadline">Asia/Tashkent wall time on <paramref name="Date"/>; stored as a UTC instant.</param>
public sealed record MenuRequest(
    DateOnly Date, TimeOnly Deadline, TimeOnly? DeliveryFrom, TimeOnly? DeliveryTo, List<MenuItemRequest>? Items);

/// <param name="PublishAt">Null or past: publish now (status open). Later: scheduled until then.</param>
public sealed record PublishMenuRequest(List<long>? GroupIds, DateTimeOffset? PublishAt);

public sealed record CopyMenuRequest(DateOnly Date);

/// <param name="Price">Draft or scheduled menus only: after publishing the price is fixed.</param>
/// <param name="PortionLimit">A new limit; never below the portions already sold.</param>
/// <param name="Unlimited">True removes the limit.</param>
/// <param name="SoldOut">The cook's "tugadi" mark.</param>
public sealed record MenuItemPatch(long? Price, int? PortionLimit, bool? Unlimited, bool? SoldOut);

public sealed record MenuItemResponse(
    long Id, long? DishId, string Name, DishCategory Category, string? PhotoUrl, long Price, int? PortionLimit, int SoldCount, bool SoldOut);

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
    List<MenuPostResponse> Posts);

/// <summary>One row of the menus list: only what the list screen shows (date, deadline, status).</summary>
public sealed record MenuListItem(long Id, DateOnly Date, DateTimeOffset DeadlineAt, MenuStatus Status);

/// <param name="GroupIds">The groups the copied menu was posted to (still linked): the default for publishing.</param>
public sealed record CopiedMenuResponse(MenuResponse Menu, List<long> GroupIds);

/// <summary>
/// Daily menus (SPEC "Oshpaz paneli" 4, "Menyu e'loni"). One menu per day. A draft is edited freely; publishing
/// opens it (or schedules it) and queues one <c>pending</c> <c>menu_posts</c> row per chosen group. After publishing,
/// dishes can still be added and marked "tugadi", limits changed (never below what is sold); prices are fixed.
/// "Close now" closes the menu at once, as the deadline job would (bonus, ledger, summary); before the deadline the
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
            long id, OshpazimDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
            await LoadAsync(db, id, urls, cancellationToken) is { } menu ? TypedResults.Ok(menu) : TypedResults.NotFound());
        group.MapPost("", CreateAsync);
        group.MapPut("{id:long}", UpdateAsync);
        group.MapPost("copy-last", CopyLastAsync);
        group.MapPost("{id:long}/publish", PublishAsync);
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
        DateOnly? from, OshpazimDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var since = from ?? TashkentTime.Today(time.GetUtcNow()).AddDays(-30);
        var menus = await db.DailyMenus.AsNoTracking().Where(menu => menu.Date >= since)
            .OrderByDescending(menu => menu.Date)
            .Select(menu => new MenuListItem(menu.Id, menu.Date, menu.DeadlineAt, menu.Status))
            .Take(100).ToListAsync(cancellationToken);
        return TypedResults.Ok(menus);
    }

    private static async Task<Results<Created<MenuResponse>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        MenuRequest request, ClaimsPrincipal user, OshpazimDbContext db, ImageUrls urls, TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (await ValidateAsync(request, db, time, cancellationToken) is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (await ExistingMenuAsync(db, request.Date, exceptId: null, cancellationToken) is { } existing)
        {
            return MenuExists(existing);
        }

        var menu = new DailyMenu { CookId = user.GetCookId() };
        ApplyTimes(menu, request.Date, request.Deadline, request.DeliveryFrom, request.DeliveryTo);
        if (await SaveNewAsync(db, menu, request.Items ?? [], cancellationToken) is { } conflict)
        {
            return conflict;
        }

        return TypedResults.Created($"/api/cook/menus/{menu.Id}", (await LoadAsync(db, menu.Id, urls, cancellationToken))!);
    }

    /// <summary>
    /// A draft or scheduled menu's times and items, replaced whole. Writes the menu's items, so it takes the menu lock
    /// first (<see cref="LockMenuAsync"/>) and checks the status of the locked row: a publish that opened the menu
    /// meanwhile makes it 409 <c>menu_published</c>.
    /// </summary>
    private static async Task<Results<Ok<MenuResponse>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        long id, MenuRequest request, ClaimsPrincipal user, OshpazimDbContext db, ImageUrls urls, TimeProvider time,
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
                    return CookProblems.Conflict("menu_published", "A published menu is changed item by item.");
                }

                if (await ValidateAsync(request, db, time, cancellationToken) is { } errors)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                if (await ExistingMenuAsync(db, request.Date, exceptId: menu.Id, cancellationToken) is { } existing)
                {
                    return MenuExists(existing);
                }

                ApplyTimes(menu, request.Date, request.Deadline, request.DeliveryFrom, request.DeliveryTo);
                db.DailyMenuItems.RemoveRange(await db.DailyMenuItems.Where(item => item.MenuId == menu.Id).ToListAsync(cancellationToken));
                db.DailyMenuItems.AddRange(NewItems(menu, request.Items ?? []));
                await db.SaveChangesAsync(cancellationToken);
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
        CopyMenuRequest request, ClaimsPrincipal user, OshpazimDbContext db, ImageUrls urls, TimeProvider time,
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

        var items = await db.DailyMenuItems.AsNoTracking()
            .Where(item => item.MenuId == source.Id)
            .Join(db.Dishes.Where(dish => !dish.Archived), item => item.DishId, dish => dish.Id, (item, _) => item)
            .OrderBy(item => item.Id)
            .Select(item => new MenuItemRequest(item.DishId ?? 0, item.Price, item.PortionLimit))
            .ToListAsync(cancellationToken);
        var groupIds = await db.MenuPosts.AsNoTracking()
            .Where(post => post.MenuId == source.Id)
            .Join(db.TgGroups.Where(group => PostableGroups.Contains(group.BotStatus)), post => post.GroupId, group => group.Id, (post, _) => post.GroupId)
            .OrderBy(id => id)
            .ToListAsync(cancellationToken);

        var menu = new DailyMenu { CookId = user.GetCookId() };
        ApplyTimes(
            menu,
            request.Date,
            TashkentTime.TimeOfDay(source.DeadlineAt),
            source.DeliveryFrom is { } from ? TashkentTime.TimeOfDay(from) : null,
            source.DeliveryTo is { } to ? TashkentTime.TimeOfDay(to) : null);
        if (await SaveNewAsync(db, menu, items, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        return TypedResults.Ok(new CopiedMenuResponse((await LoadAsync(db, menu.Id, urls, cancellationToken))!, groupIds));
    }

    private static async Task<Results<Ok<MenuResponse>, NotFound, ProblemHttpResult>> PublishAsync(
        long id, PublishMenuRequest request, ClaimsPrincipal user, OshpazimDbContext db, ImageUrls urls, TimeProvider time,
        MenuPostSignal postSignal, CancellationToken cancellationToken)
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

        // A suspended cook keeps the data but publishes no new menu (SPEC "Oshpaz holatlari").
        if (await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(
            cook => cook.Id == cookId && cook.Status == CookStatus.Suspended, cancellationToken))
        {
            return CookProblems.Conflict("cook_suspended", "The account is suspended: new menus cannot be published.");
        }

        var now = time.GetUtcNow();
        if (menu.DeadlineAt <= now)
        {
            return CookProblems.Conflict("deadline_passed", "The order deadline has already passed.");
        }

        if (!await db.DailyMenuItems.AnyAsync(item => item.MenuId == menu.Id, cancellationToken))
        {
            return CookProblems.BadRequest("no_items", "Add at least one dish before publishing.");
        }

        var groupIds = (request.GroupIds ?? []).Distinct().ToList();
        var postable = await db.TgGroups
            .CountAsync(group => groupIds.Contains(group.Id) && PostableGroups.Contains(group.BotStatus), cancellationToken);
        if (postable != groupIds.Count)
        {
            return CookProblems.BadRequest("invalid_groups", "Every group must be linked and still have the bot.");
        }

        if (request.PublishAt is { } publishAt && publishAt > now)
        {
            if (publishAt >= menu.DeadlineAt)
            {
                return CookProblems.BadRequest("publish_after_deadline", "Publish before the order deadline.");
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
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        postSignal.Notify(); // after the commit: the publisher finds the new pending posts at once
        return TypedResults.Ok((await LoadAsync(db, menu.Id, urls, cancellationToken))!);
    }

    /// <summary>
    /// "Qayta yuborish": a failed post of a menu still taking orders goes back to pending, its attempts reset
    /// (SPEC "Menyu posti"). Only failed posts: a posted one is never sent twice.
    /// </summary>
    private static async Task<Results<Ok<MenuResponse>, NotFound, ProblemHttpResult>> RetryPostAsync(
        long id, long groupId, OshpazimDbContext db, ImageUrls urls, TimeProvider time, MenuPostSignal postSignal,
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
        long id, MenuItemRequest request, ClaimsPrincipal user, OshpazimDbContext db, ImageUrls urls, TimeProvider time,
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

            if (await ValidateItemsAsync([request], db, cancellationToken) is { } errors)
            {
                return TypedResults.ValidationProblem(errors);
            }

            if (await db.DailyMenuItems.AnyAsync(item => item.MenuId == menu.Id && item.DishId == request.DishId, cancellationToken))
            {
                return CookProblems.Conflict("dish_on_menu", "This dish is already on the menu.");
            }

            var item = NewItems(menu, [request]).Single();
            db.DailyMenuItems.Add(item);
            await db.SaveChangesAsync(cancellationToken);
            var added = await LoadItemAsync(db, item.Id, urls, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return TypedResults.Ok(added);
        }
        catch (Exception error) when (IsLockTimeout(error))
        {
            return MenuBusy();
        }
    }

    private static async Task<Results<Ok<MenuItemResponse>, NotFound, ValidationProblem, ProblemHttpResult>> PatchItemAsync(
        long id, long itemId, MenuItemPatch request, ClaimsPrincipal user, OshpazimDbContext db, ImageUrls urls,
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
        long id, long itemId, ClaimsPrincipal user, OshpazimDbContext db, CancellationToken cancellationToken)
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

            db.DailyMenuItems.Remove(item);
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
    /// the write checks is current. No item or order row is locked before the menu. The wait is bounded by
    /// <c>lock_timeout</c>: a lock held longer ends the write with <see cref="PostgresErrorCodes.LockNotAvailable"/>,
    /// answered as 409 <c>menu_busy</c> (<see cref="IsLockTimeout"/>). Raw SQL bypasses the tenant filter, so it
    /// carries cook_id itself. The menu comes back tracked and is read only here, so a caller that changes it (the PUT)
    /// saves the locked row, never an earlier read.
    /// </summary>
    private static async Task<DailyMenu?> LockMenuAsync(OshpazimDbContext db, long id, long cookId, CancellationToken cancellationToken)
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
    /// for orders in flight (they hold the menu FOR SHARE). Closing the day (bonus, ledger, summary) is step 7.
    /// </summary>
    /// <summary>
    /// "Qabulni hozir yopish": the deadline becomes now and the menu closes in this request, exactly as the deadline
    /// job closes it (<see cref="MenuCloser"/>), so the summary comes at once.
    /// </summary>
    private static async Task<Results<Ok<MenuResponse>, NotFound, ProblemHttpResult>> CloseNowAsync(
        long id, OshpazimDbContext db, ImageUrls urls, MenuCloser closer, CookNotifications notifications, AfterCommit afterCommit,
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
        long id, ClaimsPrincipal user, OshpazimDbContext db, ImageUrls urls, TimeProvider time, CancellationToken cancellationToken)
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
        long id, ClaimsPrincipal user, OshpazimDbContext db, DeadlineSummary summary, CookViewer viewer, CancellationToken cancellationToken)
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

    private static async Task<Dictionary<string, string[]>?> ValidateAsync(
        MenuRequest request, OshpazimDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var errors = await ValidateItemsAsync(request.Items ?? [], db, cancellationToken) ?? [];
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
        IReadOnlyList<MenuItemRequest> items, OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var dishIds = items.Select(item => item.DishId).ToList();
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

    private static IEnumerable<DailyMenuItem> NewItems(DailyMenu menu, IEnumerable<MenuItemRequest> items) =>
        items.Select(item => new DailyMenuItem
        {
            CookId = menu.CookId,
            MenuId = menu.Id,
            DishId = item.DishId,
            Price = item.Price,
            PortionLimit = item.PortionLimit,
        });

    /// <summary>Inserts the menu and its items in one transaction; a parallel menu for the same day is a 409.</summary>
    private static async Task<ProblemHttpResult?> SaveNewAsync(
        OshpazimDbContext db, DailyMenu menu, IReadOnlyList<MenuItemRequest> items, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            db.DailyMenus.Add(menu);
            await db.SaveChangesAsync(cancellationToken);
            db.DailyMenuItems.AddRange(NewItems(menu, items));
            await db.SaveChangesAsync(cancellationToken);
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

    private static Task<long?> ExistingMenuAsync(OshpazimDbContext db, DateOnly date, long? exceptId, CancellationToken cancellationToken) =>
        db.DailyMenus.Where(menu => menu.Date == date && menu.Status != MenuStatus.Cancelled && menu.Id != exceptId)
            .Select(menu => (long?)menu.Id)
            .FirstOrDefaultAsync(cancellationToken);

    private static ProblemHttpResult MenuExists(long existingMenuId) =>
        CookProblems.Conflict("menu_exists", "There is already a menu for this day.", ("existingMenuId", existingMenuId));

    internal static async Task<MenuResponse?> LoadAsync(OshpazimDbContext db, long id, ImageUrls urls, CancellationToken cancellationToken)
    {
        var menu = await db.DailyMenus.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (menu is null)
        {
            return null;
        }

        var items = await ItemsQuery(db).Where(row => row.Item.MenuId == id).OrderBy(row => row.Dish.Category).ThenBy(row => row.Item.Id)
            .ToListAsync(cancellationToken);
        var posts = await db.MenuPosts.AsNoTracking().Where(post => post.MenuId == id)
            .Join(db.TgGroups, post => post.GroupId, group => group.Id, (post, group) => new { post, group.Title })
            .OrderBy(row => row.post.GroupId)
            .Select(row => new MenuPostResponse(row.post.GroupId, row.Title, row.post.Status, row.post.Error))
            .ToListAsync(cancellationToken);

        return new MenuResponse(
            menu.Id, menu.Date, menu.DeadlineAt, menu.DeliveryFrom, menu.DeliveryTo, menu.Status, menu.PublishAt,
            items.Select(row => ToResponse(row.Item, row.Dish, urls)).ToList(), posts);
    }

    private static async Task<MenuItemResponse> LoadItemAsync(OshpazimDbContext db, long itemId, ImageUrls urls, CancellationToken cancellationToken)
    {
        var row = await ItemsQuery(db).SingleAsync(row => row.Item.Id == itemId, cancellationToken);
        return ToResponse(row.Item, row.Dish, urls);
    }

    private static IQueryable<ItemWithDish> ItemsQuery(OshpazimDbContext db) =>
        db.DailyMenuItems.AsNoTracking()
            .Join(db.Dishes.AsNoTracking(), item => item.DishId, dish => dish.Id, (item, dish) => new ItemWithDish { Item = item, Dish = dish });

    private static MenuItemResponse ToResponse(DailyMenuItem item, Dish dish, ImageUrls urls) => new(
        item.Id, item.DishId, dish.Name, dish.Category, urls.For(dish.PhotoKey), item.Price, item.PortionLimit, item.SoldCount, item.SoldOut);

    /// <summary>A member-init projection (not a positional record), so EF can still filter and order on it.</summary>
    private sealed class ItemWithDish
    {
        public required DailyMenuItem Item { get; init; }

        public required Dish Dish { get; init; }
    }
}
