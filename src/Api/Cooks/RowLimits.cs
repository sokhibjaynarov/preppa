using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Cooks;

/// <summary>
/// Most dishes, sets and addresses there can be (SPEC "Boshqa qoidalar"). They are archived, never deleted, so each kind has
/// two limits: one for the active rows and a higher one for all of them, or its table could grow without end. Counted before
/// the insert, without a lock: parallel requests may pass a limit by a few, which harms nobody.
/// </summary>
internal static class RowLimits
{
    public static async Task<ProblemHttpResult?> NewDishAsync(PreppaDbContext db, CancellationToken cancellationToken) =>
        await RestoredDishAsync(db, cancellationToken)
        ?? (await db.Dishes.CountAsync(cancellationToken) >= Dish.MaxPerCook ? ArchiveFull() : null);

    public static async Task<ProblemHttpResult?> RestoredDishAsync(PreppaDbContext db, CancellationToken cancellationToken) =>
        await db.Dishes.CountAsync(dish => !dish.Archived, cancellationToken) >= Dish.MaxActivePerCook
            ? CookProblems.Conflict("dish_limit", $"At most {Dish.MaxActivePerCook} dishes.")
            : null;

    public static async Task<ProblemHttpResult?> NewSetAsync(PreppaDbContext db, CancellationToken cancellationToken) =>
        await RestoredSetAsync(db, cancellationToken)
        ?? (await db.DishSets.CountAsync(cancellationToken) >= DishSet.MaxPerCook ? ArchiveFull() : null);

    public static async Task<ProblemHttpResult?> RestoredSetAsync(PreppaDbContext db, CancellationToken cancellationToken) =>
        await db.DishSets.CountAsync(set => !set.Archived, cancellationToken) >= DishSet.MaxActivePerCook
            ? CookProblems.Conflict("set_limit", $"At most {DishSet.MaxActivePerCook} sets.")
            : null;

    public static async Task<ProblemHttpResult?> NewSharedAddressAsync(PreppaDbContext db, CancellationToken cancellationToken) =>
        await RestoredSharedAddressAsync(db, cancellationToken)
        ?? (await CookAddressEndpoints.Shared(db).CountAsync(cancellationToken) >= Address.MaxShared ? ArchiveFull() : null);

    public static async Task<ProblemHttpResult?> RestoredSharedAddressAsync(PreppaDbContext db, CancellationToken cancellationToken) =>
        await CookAddressEndpoints.Shared(db).CountAsync(address => address.Active, cancellationToken) >= Address.MaxActiveShared
            ? CookProblems.Conflict("address_limit", $"At most {Address.MaxActiveShared} shared addresses.")
            : null;

    /// <summary>A customer's own new address. A deleted one stays in the table: orders point at it.</summary>
    public static async Task<ProblemHttpResult?> NewPersonalAddressAsync(PreppaDbContext db, long customerId, CancellationToken cancellationToken)
    {
        var own = CookCustomerEndpoints.Personal(db, customerId);
        if (await own.CountAsync(address => address.Active, cancellationToken) >= Address.MaxActivePersonal)
        {
            return CookProblems.Conflict("personal_address_limit", $"At most {Address.MaxActivePersonal} addresses.");
        }

        return await own.CountAsync(cancellationToken) >= Address.MaxPersonal
            ? CookProblems.Conflict("address_history_full", $"At most {Address.MaxPersonal} addresses, deleted ones included.")
            : null;
    }

    /// <summary>The same limits for a phone customer's address the cook types: one code, with a text for the cook.</summary>
    public static async Task<ProblemHttpResult?> NewPhoneCustomerAddressAsync(PreppaDbContext db, long customerId, CancellationToken cancellationToken) =>
        await NewPersonalAddressAsync(db, customerId, cancellationToken) is null
            ? null
            : CookProblems.Conflict("customer_address_limit", $"At most {Address.MaxActivePersonal} addresses of one customer.");

    private static ProblemHttpResult ArchiveFull() =>
        CookProblems.Conflict("archive_full", "Too many archived ones: restore one of them instead.");
}
