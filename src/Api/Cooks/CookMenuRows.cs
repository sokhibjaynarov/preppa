using System.Linq.Expressions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Cooks;

/// <summary>
/// The rows a menu's items request becomes (step 17, SPEC "Setlar" → "Sotuv usuli", "Yashirin porsiya qatorlari"): set
/// rows with their composition copied from the catalog, listed dish rows, and one hidden row (<c>listed = false</c>,
/// catalog price) for every component dish of a chosen set that is not sold on its own. A hidden dish request carries
/// only the cook's limit for such a component; one for a dish in no chosen set is dropped.
/// </summary>
internal static class CookMenuRows
{
    /// <summary>
    /// The planned rows; <see cref="Compositions"/> holds each set row's copied composition, <see cref="Bonuses"/> each
    /// listed row's bonus ids in order (cook bonuses, 2026-12-16).
    /// </summary>
    internal sealed record Plan(
        List<DailyMenuItem> Rows, Dictionary<DailyMenuItem, List<(long DishId, int Qty)>> Compositions, Dictionary<DailyMenuItem, List<long>> Bonuses);

    /// <summary>Either the plan, a field validation problem, or a coded problem.</summary>
    internal sealed record Outcome(Plan? Plan, Dictionary<string, string[]>? Errors, ProblemHttpResult? Problem);

    public static bool IsSet(MenuItemRequest item) => item.SetId is not null;

    /// <summary>Exactly one of dishId and setId, and the kind the sell mode sells (400 <c>item_kind</c>, <c>sets_not_allowed</c>, <c>dishes_not_allowed</c>).</summary>
    public static ProblemHttpResult? CheckKinds(MenuSellMode mode, IReadOnlyList<MenuItemRequest> items)
    {
        if (items.Any(item => (item.DishId is null) == (item.SetId is null)))
        {
            return CookProblems.BadRequest("item_kind", "Each item is either a dish or a set.");
        }

        if (mode == MenuSellMode.Separate && items.Any(IsSet))
        {
            return CookProblems.BadRequest("sets_not_allowed", "This menu sells dishes only.");
        }

        return mode == MenuSellMode.Sets && items.Any(item => !IsSet(item) && item.Listed != false)
            ? CookProblems.BadRequest("dishes_not_allowed", "This menu sells sets only.")
            : null;
    }

    /// <summary>
    /// Validates <paramref name="items"/> against <paramref name="mode"/> and the catalog and plans the rows. A listed row
    /// without <c>bonusIds</c> takes its dish's or set's bonuses from the last menu before <paramref name="date"/> (the
    /// menu's date when null).
    /// </summary>
    public static async Task<Outcome> PlanAsync(
        PreppaDbContext db, DailyMenu menu, MenuSellMode mode, IReadOnlyList<MenuItemRequest> items, CancellationToken cancellationToken,
        DateOnly? date = null)
    {
        if (CheckKinds(mode, items) is { } kindProblem)
        {
            return new Outcome(null, null, kindProblem);
        }

        var errors = new Dictionary<string, string[]>();
        var dishItems = items.Where(item => !IsSet(item)).ToList();
        var setItems = items.Where(IsSet).ToList();
        var listed = dishItems.Where(item => item.Listed != false).ToList();
        var hidden = dishItems.Where(item => item.Listed == false).ToList();

        var dishIds = dishItems.Select(item => item.DishId!.Value).ToList();
        if (dishIds.Distinct().Count() != dishIds.Count)
        {
            errors["items"] = ["A dish appears twice."];
        }

        var setIds = setItems.Select(item => item.SetId!.Value).ToList();
        if (setIds.Distinct().Count() != setIds.Count)
        {
            errors["items"] = ["A set appears twice."];
        }

        // Plain tenant queries: another cook's dish or set is not found.
        var listedIds = listed.Select(item => item.DishId!.Value).Distinct().ToList();
        if (await db.Dishes.CountAsync(dish => listedIds.Contains(dish.Id) && !dish.Archived, cancellationToken) != listedIds.Count)
        {
            errors["items.dishId"] = ["Unknown or archived dish."];
        }

        var sets = await db.DishSets.AsNoTracking().Where(set => setIds.Contains(set.Id) && !set.Archived).ToListAsync(cancellationToken);
        if (sets.Count != setIds.Distinct().Count())
        {
            errors["items.setId"] = ["Unknown or archived set."];
        }

        if (listed.Any(item => item.Price is < 0 or > CookDishEndpoints.MaxPrice))
        {
            errors["items.price"] = [$"0–{CookDishEndpoints.MaxPrice} so'm."];
        }

        if (setItems.Any(item => item.Price is < 1 or > CookDishEndpoints.MaxPrice))
        {
            errors["items.price"] = [$"A set costs 1–{CookDishEndpoints.MaxPrice} so'm."];
        }

        if (items.Any(item => item.PortionLimit is < 1 or > CookDishEndpoints.MaxLimit))
        {
            errors["items.portionLimit"] = [$"Empty (no limit) or 1–{CookDishEndpoints.MaxLimit}."];
        }

        if (MenuBonuses.FieldError(items) is { } bonusError)
        {
            errors["items.bonusIds"] = [bonusError];
        }

        if (errors.Count > 0)
        {
            return new Outcome(null, errors, null);
        }

        var keepArchived = await MenuBonuses.ArchivedOnMenuAsync(db, menu.Id, cancellationToken);
        if (await MenuBonuses.CheckIdsAsync(db, items, keepArchived, cancellationToken) is { } bonusProblem)
        {
            return new Outcome(null, null, bonusProblem);
        }

        var compositions = await CatalogCompositionsAsync(db, setIds, cancellationToken);
        if (compositions.Values.SelectMany(rows => rows).Any(row => row.Archived))
        {
            return new Outcome(null, null, SetHasArchivedDish());
        }

        var catalogPrices = compositions.Values.SelectMany(rows => rows).DistinctBy(row => row.DishId).ToDictionary(row => row.DishId, row => row.Price);
        var listedById = listed.ToDictionary(item => item.DishId!.Value);
        var hiddenById = hidden.DistinctBy(item => item.DishId).ToDictionary(item => item.DishId!.Value);

        (Dictionary<long, List<long>> Dishes, Dictionary<long, List<long>> Sets) defaults = items.Any(item => item.BonusIds is null && (IsSet(item) || item.Listed != false))
            ? await MenuBonuses.DefaultsAsync(db, date ?? menu.Date, cancellationToken)
            : ([], []);
        var plan = new Plan([], [], []);
        foreach (var item in setItems)
        {
            var row = NewRow(menu, setId: item.SetId, dishId: null, item.Price, item.PortionLimit, listedRow: true);
            plan.Rows.Add(row);
            plan.Compositions[row] = compositions[item.SetId!.Value].Select(component => (component.DishId, component.Qty)).ToList();
            plan.Bonuses[row] = item.BonusIds ?? defaults.Sets.GetValueOrDefault(item.SetId!.Value) ?? [];
        }

        foreach (var item in listed)
        {
            var row = NewRow(menu, null, item.DishId, item.Price, item.PortionLimit, listedRow: true);
            plan.Rows.Add(row);
            plan.Bonuses[row] = item.BonusIds ?? defaults.Dishes.GetValueOrDefault(item.DishId!.Value) ?? [];
        }

        foreach (var (dishId, price) in catalogPrices.Where(component => !listedById.ContainsKey(component.Key)))
        {
            plan.Rows.Add(NewRow(menu, null, dishId, price, hiddenById.GetValueOrDefault(dishId)?.PortionLimit, listedRow: false));
        }

        return new Outcome(plan, null, null);
    }

    /// <summary>Inserts the planned rows, then their composition copies and bonus links (they need the rows' ids).</summary>
    public static async Task SaveAsync(PreppaDbContext db, Plan plan, CancellationToken cancellationToken)
    {
        db.DailyMenuItems.AddRange(plan.Rows);
        await db.SaveChangesAsync(cancellationToken);
        db.DailyMenuSetItems.AddRange(plan.Compositions.Where(pair => plan.Rows.Contains(pair.Key)).SelectMany(pair => pair.Value.Select(component => new DailyMenuSetItem
        {
            CookId = pair.Key.CookId, MenuItemId = pair.Key.Id, DishId = component.DishId, Qty = component.Qty,
        })));
        db.MenuItemBonuses.AddRange(plan.Rows.SelectMany(row => MenuBonuses.NewLinks(row, plan.Bonuses.GetValueOrDefault(row) ?? [])));
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Removes every row of a draft menu: composition copies and bonus links first (foreign keys are Restrict).</summary>
    public static async Task DeleteAllAsync(PreppaDbContext db, DailyMenu menu, CancellationToken cancellationToken)
    {
        var rowIds = RowsOf(db, menu).Select(row => row.Id);
        await MenuBonuses.DeleteAsync(db, menu.CookId, rowIds, cancellationToken);
        await ComponentsOf(db, menu).Where(component => rowIds.Contains(component.MenuItemId)).ExecuteDeleteAsync(cancellationToken);
        await RowsOf(db, menu).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// A row removed from a menu nobody has ordered from (step 17); the caller saves. A set takes its composition copy and
    /// every hidden row no other set on the menu still holds. A dish sold on its own that a set on the menu holds turns
    /// hidden (catalog price); a hidden component row stays (409 <c>set_component</c>): its set is removed instead.
    /// </summary>
    public static async Task<ProblemHttpResult?> RemoveRowAsync(
        PreppaDbContext db, DailyMenu menu, DailyMenuItem item, CancellationToken cancellationToken)
    {
        if (item.Listed)
        {
            // Removed, or (a set's component) turned hidden: either way the row has no bonuses any more.
            await MenuBonuses.DeleteAsync(db, menu.CookId, RowsOf(db, menu).Where(row => row.Id == item.Id).Select(row => row.Id), cancellationToken);
        }

        var menuRowIds = RowsOf(db, menu).Select(row => row.Id);
        if (item.SetId is not null)
        {
            await ComponentsOf(db, menu).Where(component => component.MenuItemId == item.Id).ExecuteDeleteAsync(cancellationToken);
            var held = ComponentsOf(db, menu).Where(component => menuRowIds.Contains(component.MenuItemId)).Select(component => component.DishId);
            await RowsOf(db, menu)
                .Where(row => row.DishId != null && !row.Listed && !held.Contains(row.DishId!.Value))
                .ExecuteDeleteAsync(cancellationToken);
            db.DailyMenuItems.Remove(item);
            return null;
        }

        var isComponent = await ComponentsOf(db, menu).AnyAsync(
            component => menuRowIds.Contains(component.MenuItemId) && component.DishId == item.DishId, cancellationToken);
        if (!isComponent)
        {
            db.DailyMenuItems.Remove(item);
            return null;
        }

        if (!item.Listed)
        {
            return CookProblems.Conflict("set_component", "This dish is in a set on the menu: remove the set instead.");
        }

        item.Listed = false;
        item.Price = await db.Dishes.IgnoreQueryFilters([TenantFilter.Name])
            .Where(dish => dish.Id == item.DishId && dish.CookId == menu.CookId).Select(dish => dish.Price).SingleAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// The menu's rows, and every composition copy of its cook, by an explicit cook scope: what a publish does to the rows
    /// also runs when a scheduled menu opens, and the menu post worker has no tenant.
    /// </summary>
    private static IQueryable<DailyMenuItem> RowsOf(PreppaDbContext db, DailyMenu menu) =>
        db.DailyMenuItems.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.MenuId == menu.Id && row.CookId == menu.CookId);

    private static IQueryable<DailyMenuSetItem> ComponentsOf(PreppaDbContext db, DailyMenu menu) =>
        db.DailyMenuSetItems.IgnoreQueryFilters([TenantFilter.Name]).Where(component => component.CookId == menu.CookId);

    /// <summary>A catalog set's current composition with each dish's catalog price and archive mark, in composition order.</summary>
    internal sealed record CatalogComponent(long DishId, int Qty, long Price, bool Archived);

    public static async Task<Dictionary<long, List<CatalogComponent>>> CatalogCompositionsAsync(
        PreppaDbContext db, IReadOnlyCollection<long> setIds, CancellationToken cancellationToken)
    {
        var rows = await db.DishSetItems.AsNoTracking()
            .Where(item => setIds.Contains(item.SetId))
            .Join(db.Dishes, item => item.DishId, dish => dish.Id, (item, dish) => new { item.Id, item.SetId, item.DishId, item.Qty, dish.Price, dish.Archived })
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);
        return setIds.Distinct().ToDictionary(
            id => id,
            id => rows.Where(row => row.SetId == id).Select(row => new CatalogComponent(row.DishId, row.Qty, row.Price, row.Archived)).ToList());
    }

    public static ProblemHttpResult SetHasArchivedDish() =>
        CookProblems.BadRequest("set_has_archived_dish", "A dish of this set is archived: change the set first.");

    /// <summary>
    /// The plan sells something (spec "Taom yo'q bo'lsa menyu yaratilmaydi"): a set row or a dish sold on its own. Hidden
    /// component rows alone sell nothing.
    /// </summary>
    public static bool Sells(Plan plan) => plan.Rows.Any(row => row.SetId is not null || row.Listed);

    /// <summary>400 <c>no_items</c>: the menu sells no dish and no set.</summary>
    public static ProblemHttpResult NoItems() =>
        CookProblems.BadRequest("no_items", "Add at least one dish or set to the menu.");

    /// <summary>
    /// A new menu that sells nothing: 400 <c>no_dishes</c> when the cook has no active (not archived) dish, so the Mini App
    /// sends them to the catalog first; else 400 <c>no_items</c>. A plain tenant query: another cook's dishes do not count.
    /// </summary>
    public static async Task<ProblemHttpResult> NothingSoldAsync(PreppaDbContext db, CancellationToken cancellationToken) =>
        await db.Dishes.AnyAsync(dish => !dish.Archived, cancellationToken)
            ? NoItems()
            : CookProblems.BadRequest("no_dishes", "Add a dish to the catalog before making a menu.");

    /// <summary>
    /// A row that can still be sold: a dish row whose dish is not archived, a set row whose set is not archived and whose
    /// composition copy holds no archived dish. The one rule of the publish check (<see cref="CheckPublishableAsync"/>) and
    /// of the cook menu's <c>archived</c> mark (spec "Taom yo'q bo'lsa menyu yaratilmaydi"). The rows it filters bring the
    /// cook scope: a row's dish, set and composition are always the row's own cook's (composite foreign keys).
    /// </summary>
    public static Expression<Func<DailyMenuItem, bool>> Sellable(PreppaDbContext db) => item =>
        (item.SetId != null
            && db.DishSets.Any(set => set.Id == item.SetId && !set.Archived)
            && !db.DailyMenuSetItems.Any(component => component.MenuItemId == item.Id
                && db.Dishes.Any(dish => dish.Id == component.DishId && dish.Archived)))
        || (item.DishId != null && db.Dishes.Any(dish => dish.Id == item.DishId && !dish.Archived));

    /// <summary>
    /// The publish check of the sell mode (SPEC "Sotuv usuli"): separate needs a dish, sets a set, mixed both a set and a
    /// dish sold on its own (a hidden component row is not enough). Only what can still be sold counts: a dish row whose
    /// dish is not archived, a set row whose set is not archived and whose composition copy holds no archived dish.
    /// </summary>
    public static async Task<ProblemHttpResult?> CheckPublishableAsync(PreppaDbContext db, DailyMenu menu, CancellationToken cancellationToken)
    {
        var sellable = RowsOf(db, menu).Where(Sellable(db));
        var hasSet = await sellable.AnyAsync(item => item.SetId != null, cancellationToken);
        var hasDish = await sellable.AnyAsync(item => item.DishId != null && item.Listed, cancellationToken);
        var (enough, any) = menu.SellMode switch
        {
            MenuSellMode.Sets => (hasSet, hasSet),
            MenuSellMode.Mixed => (hasSet && hasDish, hasSet || hasDish),
            _ => (hasDish, hasDish),
        };
        if (!any)
        {
            return CookProblems.BadRequest("no_items", "Add at least one dish before publishing.");
        }

        return enough ? null : CookProblems.BadRequest("mixed_needs_both", "A mixed menu needs at least one set and one dish sold on its own.");
    }

    /// <summary>
    /// What publishing does to the menu's rows: the one rule of "publish now", of scheduling and of a scheduled menu's
    /// opening (SPEC "Oshpaz paneli" 4). Too little left to sell comes back as the problem and changes nothing. Else every
    /// row whose own dish or set is archived leaves the menu with all that hangs on it, and the archived bonuses leave the
    /// rows that stay: from here on the menu is fixed. A set that is active but holds an archived dish keeps it, as it was
    /// written. The caller holds the menu FOR UPDATE and saves.
    /// </summary>
    public static async Task<ProblemHttpResult?> PrepareToPublishAsync(PreppaDbContext db, DailyMenu menu, CancellationToken cancellationToken)
    {
        if (await CheckPublishableAsync(db, menu, cancellationToken) is { } problem)
        {
            return problem;
        }

        // Sets first: an archived dish then goes too, unless a set that stays holds it (RemoveRowAsync).
        var archived = await RowsOf(db, menu)
            .Where(row => row.Listed
                && (db.DishSets.Any(set => set.Id == row.SetId && set.Archived) || db.Dishes.Any(dish => dish.Id == row.DishId && dish.Archived)))
            .OrderBy(row => row.SetId == null).ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);
        foreach (var row in archived)
        {
            await RemoveRowAsync(db, menu, row, cancellationToken);
        }

        await MenuBonuses.DropArchivedAsync(db, menu.Id, menu.CookId, cancellationToken);
        return null;
    }

    public static DailyMenuItem NewRow(DailyMenu menu, long? setId, long? dishId, long price, int? limit, bool listedRow) => new()
    {
        CookId = menu.CookId,
        MenuId = menu.Id,
        SetId = setId,
        DishId = dishId,
        Price = price,
        PortionLimit = limit,
        Listed = listedRow,
    };
}
