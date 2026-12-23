using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Cooks;

/// <summary>One bonus of a menu row, as the cook's menu shows it: an archived one is dropped at publishing.</summary>
public sealed record MenuBonusResponse(long Id, string Name, bool Archived);

/// <summary>
/// Bonuses on menu rows (SPEC 2026-12-16 "Har bir taomga bonus" §1.7–1.13): validating a row's <c>bonusIds</c>, the last
/// choice of a dish or set (auto-fill), writing and reading the links. Plain tenant queries: the cook's own rows only.
/// </summary>
internal static class MenuBonuses
{
    /// <summary>
    /// Field errors of the rows' <c>bonusIds</c>: more than <see cref="BonusItem.MaxPerItem"/>, a repeat, or bonuses on a
    /// hidden portion row. Null when fine.
    /// </summary>
    public static string? FieldError(IEnumerable<MenuItemRequest> items)
    {
        foreach (var item in items)
        {
            if (item.BonusIds is not { } ids)
            {
                continue;
            }

            if (item.SetId is null && item.Listed == false && ids.Count > 0)
            {
                return "A hidden portion row has no bonuses.";
            }

            if (ids.Count > BonusItem.MaxPerItem)
            {
                return $"At most {BonusItem.MaxPerItem} bonuses on a row.";
            }

            if (ids.Distinct().Count() != ids.Count)
            {
                return "A bonus appears twice on a row.";
            }
        }

        return null;
    }

    /// <summary>
    /// 400 <c>bonus_not_found</c> for an id that is not the cook's, 400 <c>bonus_archived</c> for an archived one newly chosen
    /// (<paramref name="keepArchived"/>: archived ids already on this draft, which may stay until publishing).
    /// </summary>
    public static async Task<ProblemHttpResult?> CheckIdsAsync(
        PreppaDbContext db, IEnumerable<MenuItemRequest> items, IReadOnlySet<long> keepArchived, CancellationToken cancellationToken)
    {
        var ids = items.SelectMany(item => item.BonusIds ?? []).Distinct().ToList();
        if (ids.Count == 0)
        {
            return null;
        }

        var found = await db.BonusItems.AsNoTracking().Where(bonus => ids.Contains(bonus.Id))
            .Select(bonus => new { bonus.Id, bonus.Archived }).ToListAsync(cancellationToken);
        if (found.Count != ids.Count)
        {
            return CookProblems.BadRequest("bonus_not_found", "Unknown bonus.");
        }

        return found.Any(bonus => bonus.Archived && !keepArchived.Contains(bonus.Id))
            ? CookProblems.BadRequest("bonus_archived", "This bonus is archived: restore it first.")
            : null;
    }

    /// <summary>The archived bonuses linked to a menu's rows (they may stay on its draft until publishing).</summary>
    public static async Task<HashSet<long>> ArchivedOnMenuAsync(PreppaDbContext db, long menuId, CancellationToken cancellationToken)
    {
        if (menuId == 0)
        {
            return [];
        }

        var rowIds = db.DailyMenuItems.Where(item => item.MenuId == menuId).Select(item => item.Id);
        return [.. await db.MenuItemBonuses.Where(link => rowIds.Contains(link.MenuItemId))
            .Join(db.BonusItems.Where(bonus => bonus.Archived), link => link.BonusItemId, bonus => bonus.Id, (link, _) => link.BonusItemId)
            .Distinct()
            .ToListAsync(cancellationToken)];
    }

    /// <summary>
    /// Each dish's and set's bonuses on the latest menu before <paramref name="before"/> (any date when null) that was not
    /// cancelled and sold it as a listed row, in the cook's order, archived bonuses left out. A dish or set never on such
    /// a menu is absent.
    /// </summary>
    public static async Task<(Dictionary<long, List<long>> Dishes, Dictionary<long, List<long>> Sets)> DefaultsAsync(
        PreppaDbContext db, DateOnly? before, CancellationToken cancellationToken)
    {
        var rows = await db.DailyMenuItems.AsNoTracking()
            .Where(item => item.Listed)
            .Join(
                db.DailyMenus.AsNoTracking().Where(menu => menu.Status != MenuStatus.Cancelled && (before == null || menu.Date < before)),
                item => item.MenuId,
                menu => menu.Id,
                (item, menu) => new { item.Id, item.DishId, item.SetId, menu.Date, MenuId = menu.Id })
            .ToListAsync(cancellationToken);
        var latest = rows
            .GroupBy(row => (row.DishId, row.SetId))
            .Select(group => group.OrderByDescending(row => row.Date).ThenByDescending(row => row.MenuId).First())
            .ToList();
        var links = await LinksAsync(db, [.. latest.Select(row => row.Id)], activeOnly: true, cancellationToken);
        var dishes = latest.Where(row => row.DishId is not null)
            .ToDictionary(row => row.DishId!.Value, row => links[row.Id].Select(bonus => bonus.Id).ToList());
        var sets = latest.Where(row => row.SetId is not null)
            .ToDictionary(row => row.SetId!.Value, row => links[row.Id].Select(bonus => bonus.Id).ToList());
        return (dishes, sets);
    }

    /// <summary>The bonuses of the given rows, by row id, in the cook's order.</summary>
    public static async Task<ILookup<long, MenuBonusResponse>> LinksAsync(
        PreppaDbContext db, IReadOnlyCollection<long> rowIds, bool activeOnly, CancellationToken cancellationToken)
    {
        if (rowIds.Count == 0)
        {
            return Array.Empty<(long, MenuBonusResponse)>().ToLookup(pair => pair.Item1, pair => pair.Item2);
        }

        var rows = await db.MenuItemBonuses.AsNoTracking()
            .Where(link => rowIds.Contains(link.MenuItemId))
            .Join(db.BonusItems.AsNoTracking(), link => link.BonusItemId, bonus => bonus.Id, (link, bonus) => new
            {
                link.MenuItemId, link.Position, bonus.Id, bonus.Name, bonus.Archived,
            })
            .Where(row => !activeOnly || !row.Archived)
            .OrderBy(row => row.MenuItemId).ThenBy(row => row.Position)
            .ToListAsync(cancellationToken);
        return rows.ToLookup(row => row.MenuItemId, row => new MenuBonusResponse(row.Id, row.Name, row.Archived));
    }

    /// <summary>The links of a row, in order (call before the caller's save).</summary>
    public static IEnumerable<MenuItemBonus> NewLinks(DailyMenuItem row, IReadOnlyList<long> bonusIds) =>
        bonusIds.Select((bonusId, position) => new MenuItemBonus
        {
            CookId = row.CookId, MenuItemId = row.Id, BonusItemId = bonusId, Position = (short)position,
        });

    /// <summary>
    /// Drops the archived bonuses still linked to a menu's rows. Part of publishing (<see cref="CookMenuRows.PrepareToPublishAsync"/>):
    /// from then on its bonuses are fixed, like prices. Explicit cook scope, so it works without a tenant too (the menu
    /// post worker has none).
    /// </summary>
    public static Task<int> DropArchivedAsync(PreppaDbContext db, long menuId, long cookId, CancellationToken cancellationToken)
    {
        var rowIds = db.DailyMenuItems.IgnoreQueryFilters([TenantFilter.Name])
            .Where(item => item.MenuId == menuId && item.CookId == cookId)
            .Select(item => item.Id);
        var archived = db.BonusItems.IgnoreQueryFilters([TenantFilter.Name])
            .Where(bonus => bonus.CookId == cookId && bonus.Archived)
            .Select(bonus => bonus.Id);
        return db.MenuItemBonuses.IgnoreQueryFilters([TenantFilter.Name])
            .Where(link => link.CookId == cookId && rowIds.Contains(link.MenuItemId) && archived.Contains(link.BonusItemId))
            .ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// Removes the links of the given rows before the rows go (the database would cascade, but the code is explicit).
    /// Explicit cook scope, like <see cref="DropArchivedAsync"/>.
    /// </summary>
    public static Task<int> DeleteAsync(PreppaDbContext db, long cookId, IQueryable<long> rowIds, CancellationToken cancellationToken) =>
        db.MenuItemBonuses.IgnoreQueryFilters([TenantFilter.Name])
            .Where(link => link.CookId == cookId && rowIds.Contains(link.MenuItemId))
            .ExecuteDeleteAsync(cancellationToken);
}
