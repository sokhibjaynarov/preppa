using Microsoft.EntityFrameworkCore;
using Preppa.Api.Telegram.MenuPosts;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Menus;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Cooks;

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
/// Its dish or set is archived, so the publish will leave the row out; or its set holds an archived dish: that row stays,
/// but does not count as something to sell (<see cref="CookMenuRows.Sellable"/>). Never on a published menu, which keeps
/// selling its rows whatever is archived.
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

/// <param name="Error">Telegram's own words, in English: for the log and older Mini Apps.</param>
/// <param name="Reason">Why it is not out, for the cook's screen. Null once it is out: what is stored then is about its edits.</param>
public sealed record MenuPostResponse(long GroupId, string Title, MenuPostStatus Status, string? Error, MenuPostReason? Reason = null);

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

/// <summary>A menu as the cook sees it, loaded for every answer of the menu endpoints and for the "Bugun" screen.</summary>
internal static class CookMenuView
{
    public static async Task<MenuResponse?> LoadAsync(PreppaDbContext db, long id, ImageUrls urls, CancellationToken cancellationToken)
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
        var archived = await ArchivedRowIdsAsync(db, menu.Status, db.DailyMenuItems.Where(item => item.MenuId == id), cancellationToken);
        var posts = await db.MenuPosts.AsNoTracking().Where(post => post.MenuId == id)
            .Join(db.TgGroups, post => post.GroupId, group => group.Id, (post, group) => new { post, group.Title })
            .OrderBy(row => row.post.GroupId)
            .Select(row => new MenuPostResponse(
                row.post.GroupId, row.Title, row.post.Status, row.post.Error,
                row.post.Status == MenuPostStatus.Posted ? null : PostFailures.ReasonOf(row.post.Error)))
            .ToListAsync(cancellationToken);

        return new MenuResponse(
            menu.Id, menu.Date, menu.DeadlineAt, menu.DeliveryFrom, menu.DeliveryTo, menu.Status, menu.PublishAt,
            items.Select(row => ToResponse(row, components, bonuses, urls, pool.State(row.Item.Id), archived.Contains(row.Item.Id))).ToList(),
            posts, menu.SellMode);
    }

    public static async Task<MenuItemResponse> LoadItemAsync(PreppaDbContext db, long itemId, ImageUrls urls, CancellationToken cancellationToken)
    {
        var row = await ItemsQuery(db).SingleAsync(row => row.Item.Id == itemId, cancellationToken);
        var components = await ComponentsAsync(db, row.Set is null ? [] : [row.Item.Id], cancellationToken);
        var bonuses = await MenuBonuses.LinksAsync(db, [row.Item.Id], activeOnly: false, cancellationToken);
        var pool = await MenuPool.LoadAsync(db, row.Item.MenuId, cancellationToken);
        var status = await db.DailyMenus.Where(menu => menu.Id == row.Item.MenuId).Select(menu => menu.Status).SingleAsync(cancellationToken);
        var archived = await ArchivedRowIdsAsync(db, status, db.DailyMenuItems.Where(item => item.Id == itemId), cancellationToken);
        return ToResponse(row, components, bonuses, urls, pool.State(row.Item.Id), archived.Contains(itemId));
    }

    /// <summary>The ids of the given rows, all of one menu, that its publish will leave out.</summary>
    private static async Task<HashSet<long>> ArchivedRowIdsAsync(
        PreppaDbContext db, MenuStatus status, IQueryable<DailyMenuItem> rows, CancellationToken cancellationToken)
    {
        if (status is not (MenuStatus.Draft or MenuStatus.Scheduled))
        {
            return [];
        }

        var sellable = rows.Where(CookMenuRows.Sellable(db)).Select(item => item.Id);
        return (await rows.Select(item => item.Id).Where(id => !sellable.Contains(id)).ToListAsync(cancellationToken)).ToHashSet();
    }

    /// <summary>
    /// Every row with its dish or (step 17) its set: two left joins, since <c>dish_id</c> is null on a set row and an
    /// inner join would silently drop it.
    /// </summary>
    public static IQueryable<ItemRow> ItemsQuery(PreppaDbContext db) =>
        from item in db.DailyMenuItems.AsNoTracking()
        join dish in db.Dishes.AsNoTracking() on item.DishId equals (long?)dish.Id into dishes
        from dish in dishes.DefaultIfEmpty()
        join set in db.DishSets.AsNoTracking() on item.SetId equals (long?)set.Id into sets
        from set in sets.DefaultIfEmpty()
        select new ItemRow { Item = item, Dish = dish, Set = set };

    /// <summary>The composition copies of the given set rows, by row id, in composition order.</summary>
    public static async Task<ILookup<long, MenuSetComponentResponse>> ComponentsAsync(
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
    public sealed class ItemRow
    {
        public required DailyMenuItem Item { get; init; }

        public Dish? Dish { get; init; }

        public DishSet? Set { get; init; }
    }
}
