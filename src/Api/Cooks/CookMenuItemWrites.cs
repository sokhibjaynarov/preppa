using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Api.Auth;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Cooks;

/// <param name="Price">Draft or scheduled menus only: after publishing the price is fixed.</param>
/// <param name="PortionLimit">A new limit; never below the portions already sold.</param>
/// <param name="Unlimited">True removes the limit.</param>
/// <param name="SoldOut">The cook's "tugadi" mark.</param>
public sealed record MenuItemPatch(long? Price, int? PortionLimit, bool? Unlimited, bool? SoldOut);

/// <summary>
/// One item of a menu at a time: a dish or a set added, changed or taken off. Each write is one transaction that starts
/// with <see cref="LockMenuAsync"/>.
/// </summary>
internal static class CookMenuItemWrites
{
    public static async Task<Results<Ok<MenuItemResponse>, NotFound, ValidationProblem, ProblemHttpResult>> AddItemAsync(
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

            var added = await CookMenuView.LoadItemAsync(db, result.ItemId, urls, cancellationToken);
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

    public static async Task<Results<Ok<MenuItemResponse>, NotFound, ValidationProblem, ProblemHttpResult>> PatchItemAsync(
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

            var patched = await CookMenuView.LoadItemAsync(db, item.Id, urls, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return TypedResults.Ok(patched);
        }
        catch (Exception error) when (IsLockTimeout(error))
        {
            return MenuBusy();
        }
    }

    public static async Task<Results<NoContent, NotFound, ProblemHttpResult>> DeleteItemAsync(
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
    public static async Task<DailyMenu?> LockMenuAsync(PreppaDbContext db, long id, long cookId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'", cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM daily_menus WHERE id = {id} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        return await db.DailyMenus.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
    }

    /// <summary>A lock wait over <c>lock_timeout</c>: thrown by raw SQL as is, by SaveChanges inside a DbUpdateException.</summary>
    public static bool IsLockTimeout(Exception error) =>
        (error as PostgresException ?? error.InnerException as PostgresException) is { SqlState: PostgresErrorCodes.LockNotAvailable };

    public static ProblemHttpResult MenuBusy() =>
        CookProblems.Conflict("menu_busy", "The menu is being changed right now: try again in a few seconds.");

    private static bool IsChangeable(DailyMenu menu, DateTimeOffset now) =>
        menu.Status is MenuStatus.Draft or MenuStatus.Scheduled
        || (menu.Status == MenuStatus.Open && menu.DeadlineAt > now);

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
}
