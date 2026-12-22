using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Api.Auth;
using Preppa.Domain;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;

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

public sealed record CopyMenuRequest(DateOnly Date);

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
/// This class maps the routes and holds what concerns a menu as a whole: the list, a new draft, its PUT and the copy. The
/// rest is in <see cref="CookMenuPublishing"/>, <see cref="CookMenuItemWrites"/>, <see cref="CookMenuDeadline"/> and, for
/// every answer, <see cref="CookMenuView"/>.
/// </summary>
public static class CookMenuEndpoints
{
    private const string UniqueViolation = "23505";
    private const string MenuPerDayIndex = "ix_daily_menus_cook_id_date";

    public static IEndpointRouteBuilder MapCookMenuEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook/menus").RequireCookTenant();

        group.MapGet("", ListAsync);
        group.MapGet("{id:long}", async Task<Results<Ok<MenuResponse>, NotFound>> (
            long id, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
            await CookMenuView.LoadAsync(db, id, urls, cancellationToken) is { } menu ? TypedResults.Ok(menu) : TypedResults.NotFound());
        group.MapPost("", CreateAsync);
        group.MapPut("{id:long}", UpdateAsync);
        group.MapPost("copy-last", CopyLastAsync);
        group.MapPost("{id:long}/publish", CookMenuPublishing.PublishAsync);
        group.MapPost("{id:long}/groups", CookMenuPublishing.AddGroupsAsync);
        group.MapPost("{id:long}/items", CookMenuItemWrites.AddItemAsync);
        group.MapPatch("{id:long}/items/{itemId:long}", CookMenuItemWrites.PatchItemAsync);
        group.MapDelete("{id:long}/items/{itemId:long}", CookMenuItemWrites.DeleteItemAsync);
        group.MapPost("{id:long}/close-now", CookMenuDeadline.CloseNowAsync);
        group.MapPost("{id:long}/extend-deadline", CookMenuDeadline.ExtendDeadlineAsync);
        group.MapGet("{id:long}/summary", CookMenuDeadline.SummaryAsync);
        group.MapPost("{id:long}/posts/{groupId:long}/retry", CookMenuPublishing.RetryPostAsync);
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

        return TypedResults.Created($"/api/cook/menus/{menu.Id}", (await CookMenuView.LoadAsync(db, menu.Id, urls, cancellationToken))!);
    }

    /// <summary>
    /// A draft or scheduled menu's times and items, replaced whole. It must still sell a dish or a set (400
    /// <c>no_items</c>). A scheduled one opens by itself, so it must stay what it had to be when it was scheduled: a
    /// deadline after its publish time (400 <c>publish_after_deadline</c>) and what its sell mode needs (400
    /// <c>mixed_needs_both</c>). Writes the menu's items, so it takes the menu lock first (<see cref="CookMenuItemWrites.LockMenuAsync"/>)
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
                var menu = await CookMenuItemWrites.LockMenuAsync(db, id, user.GetCookId(), cancellationToken);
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
                    && CookMenuPublishing.CheckPublishTime(publishAt, menu.DeadlineAt) is { } tooLate)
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
            catch (Exception error) when (CookMenuItemWrites.IsLockTimeout(error))
            {
                return CookMenuItemWrites.MenuBusy();
            }
        }

        return TypedResults.Ok((await CookMenuView.LoadAsync(db, id, urls, cancellationToken))!);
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
            .Join(db.TgGroups.Where(group => CookMenuPublishing.PostableGroups.Contains(group.BotStatus)), post => post.GroupId, group => group.Id, (post, _) => post.GroupId)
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

        return TypedResults.Ok(new CopiedMenuResponse((await CookMenuView.LoadAsync(db, menu.Id, urls, cancellationToken))!, groupIds));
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
        var rows = await CookMenuView.ItemsQuery(db).Where(row => row.Item.MenuId == sourceMenuId).OrderBy(row => row.Item.Id).ToListAsync(cancellationToken);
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
}
