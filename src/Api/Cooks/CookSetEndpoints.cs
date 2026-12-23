using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Http;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Cooks;

public sealed record SetItemRequest(long DishId, int Qty);

/// <param name="ClientRequestId">Read only by the creation: sent again, it changes the set it made (<see cref="CreationRequests"/>).</param>
public sealed record SetRequest(
    string? Name, string? Description, long Price, int? DefaultLimit, IReadOnlyList<SetItemRequest>? Items, Guid? ClientRequestId = null);

public sealed record SetItemResponse(long DishId, string Name, DishCategory Category, long Price, int Qty, bool Archived, string? PhotoUrl);

/// <summary>
/// A catalog set. <see cref="SeparateSum"/> is the dishes' catalog prices × their counts; <see cref="Saving"/> is that
/// sum − the set price (negative when the set costs more: the form warns, saving is allowed).
/// </summary>
public sealed record SetResponse(
    long Id,
    string Name,
    string? Description,
    long Price,
    int? DefaultLimit,
    bool Archived,
    string? PhotoUrl,
    IReadOnlyList<SetItemResponse> Items,
    long SeparateSum,
    long Saving,
    bool HasArchivedDish);

/// <summary>
/// The cook's set catalog (SPEC "Setlar (17-qadam)" → "Set katalogi"): several dishes for one price. Sets are archived,
/// never deleted: menu rows point at them. A PUT replaces the whole composition; menus keep their own copy.
/// </summary>
public static class CookSetEndpoints
{
    /// <summary>A set holds at least two portions: one dish cheaper is a menu price, not a set.</summary>
    public const int MinPortions = 2;

    public static IEndpointRouteBuilder MapCookSetEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook/sets").RequireCookTenant();

        group.MapGet("", async (bool? archived, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
        {
            var wanted = archived ?? false;
            var sets = await db.DishSets.AsNoTracking()
                .Where(set => set.Archived == wanted)
                .OrderBy(set => set.Name).ThenBy(set => set.Id)
                .ToListAsync(cancellationToken);
            return TypedResults.Ok(await ToResponsesAsync(sets, db, urls, cancellationToken));
        });

        group.MapGet("{id:long}", async Task<Results<Ok<SetResponse>, NotFound>> (
            long id, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
            await db.DishSets.AsNoTracking().FirstOrDefaultAsync(set => set.Id == id, cancellationToken) is { } set
                ? TypedResults.Ok(await ToResponseAsync(set, db, urls, cancellationToken))
                : TypedResults.NotFound());

        group.MapPost("", CreateAsync);

        group.MapPut("{id:long}", async Task<Results<Ok<SetResponse>, NotFound, ValidationProblem, ProblemHttpResult>> (
            long id, SetRequest request, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
        {
            if (Validate(request) is { } errors)
            {
                return TypedResults.ValidationProblem(errors);
            }

            return await ReplaceAsync(id, request, user.GetCookId(), db, cancellationToken) switch
            {
                { Problem: { } problem } => problem,
                { Set: { } set } => TypedResults.Ok(await ToResponseAsync(set, db, urls, cancellationToken)),
                _ => TypedResults.NotFound(),
            };
        });

        group.MapPost("{id:long}/archive", (long id, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
            SetArchivedAsync(id, archived: true, db, urls, cancellationToken));

        group.MapPost("{id:long}/restore", (long id, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
            SetArchivedAsync(id, archived: false, db, urls, cancellationToken));

        group.MapPut("{id:long}/photo", async Task<Results<Ok<SetResponse>, NotFound, ProblemHttpResult>> (
            long id,
            IFormFile? file,
            ClaimsPrincipal user,
            PreppaDbContext db,
            ImageUploads uploads,
            IImageStore store,
            ImageUrls urls,
            ILogger<SetResponse> logger,
            CancellationToken cancellationToken) =>
        {
            var set = await db.DishSets.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (set is null)
            {
                return TypedResults.NotFound();
            }

            var (key, problem) = await CookPhotos.UploadAsync(file, $"cooks/{user.GetCookId()}/sets", uploads, cancellationToken);
            if (problem is not null)
            {
                return problem;
            }

            var previous = set.PhotoKey;
            set.PhotoKey = key;
            await db.SaveChangesAsync(cancellationToken);
            await CookPhotos.DeleteQuietlyAsync(store, previous, logger);
            return TypedResults.Ok(await ToResponseAsync(set, db, urls, cancellationToken));
        }).AsPhotoUpload();

        group.MapDelete("{id:long}/photo", async Task<Results<Ok<SetResponse>, NotFound>> (
            long id, PreppaDbContext db, IImageStore store, ImageUrls urls, ILogger<SetResponse> logger, CancellationToken cancellationToken) =>
        {
            var set = await db.DishSets.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (set is null)
            {
                return TypedResults.NotFound();
            }

            var previous = set.PhotoKey;
            set.PhotoKey = null;
            await db.SaveChangesAsync(cancellationToken);
            await CookPhotos.DeleteQuietlyAsync(store, previous, logger);
            return TypedResults.Ok(await ToResponseAsync(set, db, urls, cancellationToken));
        });

        return endpoints;
    }

    private static async Task<Results<Created<SetResponse>, Ok<SetResponse>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        SetRequest request, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken)
    {
        if (Validate(request) is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var cookId = user.GetCookId();
        if (await RepeatAsync(request, cookId, db, urls, cancellationToken) is { } repeat)
        {
            return repeat;
        }

        if (await CheckDishesAsync(request.Items!, allowedArchived: new HashSet<long>(), db, cancellationToken) is { } problem)
        {
            return problem;
        }

        if (await RowLimits.NewSetAsync(db, cancellationToken) is { } limit)
        {
            return limit;
        }

        var set = new DishSet { CookId = cookId, Name = request.Name!.Trim(), ClientRequestId = request.ClientRequestId };
        Apply(set, request);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.DishSets.Add(set);
        if (!await CreationRequests.SaveNewAsync(db, cancellationToken))
        {
            return (await RepeatAsync(request, cookId, db, urls, cancellationToken))!;
        }

        db.DishSetItems.AddRange(ItemsOf(set, request));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Created($"/api/cook/sets/{set.Id}", await ToResponseAsync(set, db, urls, cancellationToken));
    }

    /// <summary>The set an earlier try of this request made, saved as an edit saves it; null when there is none.</summary>
    private static async Task<Results<Created<SetResponse>, Ok<SetResponse>, ValidationProblem, ProblemHttpResult>?> RepeatAsync(
        SetRequest request, long cookId, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken)
    {
        if (request.ClientRequestId is not { } requestId
            || await db.DishSets.Where(set => set.ClientRequestId == requestId).Select(set => (long?)set.Id)
                .FirstOrDefaultAsync(cancellationToken) is not { } id)
        {
            return null;
        }

        var (saved, problem) = await ReplaceAsync(id, request, cookId, db, cancellationToken);
        return problem is not null ? problem : TypedResults.Ok(await ToResponseAsync(saved!, db, urls, cancellationToken));
    }

    /// <summary>Saves the fields and the whole composition over the set's own; neither a set nor a problem: no such set.</summary>
    private static async Task<(DishSet? Set, ProblemHttpResult? Problem)> ReplaceAsync(
        long id, SetRequest request, long cookId, PreppaDbContext db, CancellationToken cancellationToken)
    {
        // The set row first (FOR UPDATE, raw SQL carries cook_id): two saves of one set (a double tap, two devices)
        // run one after the other, each reading the composition it replaces. Without it the second delete found
        // nothing to delete (409 from EF, 500 for the cook) or hit the unique (set, dish) index.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM dish_sets WHERE id = {id} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        var set = await db.DishSets.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (set is null)
        {
            return (null, null);
        }

        // A dish archived after it went into the set may stay (the set is only marked); a newly added one may not.
        var current = await db.DishSetItems.Where(item => item.SetId == id).ToListAsync(cancellationToken);
        if (await CheckDishesAsync(request.Items!, current.Select(item => item.DishId).ToHashSet(), db, cancellationToken) is { } problem)
        {
            return (null, problem);
        }

        Apply(set, request);
        db.DishSetItems.RemoveRange(current);
        await db.SaveChangesAsync(cancellationToken);
        db.DishSetItems.AddRange(ItemsOf(set, request));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (set, null);
    }

    private static IEnumerable<DishSetItem> ItemsOf(DishSet set, SetRequest request) =>
        request.Items!.Select(item => new DishSetItem { CookId = set.CookId, SetId = set.Id, DishId = item.DishId, Qty = item.Qty });

    private static async Task<Results<Ok<SetResponse>, NotFound, ProblemHttpResult>> SetArchivedAsync(
        long id, bool archived, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken)
    {
        var set = await db.DishSets.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (set is null)
        {
            return TypedResults.NotFound();
        }

        if (set.Archived && !archived && await RowLimits.RestoredSetAsync(db, cancellationToken) is { } limit)
        {
            return limit;
        }

        set.Archived = archived;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ToResponseAsync(set, db, urls, cancellationToken));
    }

    private static Dictionary<string, string[]>? Validate(SetRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Name?.Trim() is not { Length: > 0 and <= DishSet.MaxName })
        {
            errors["name"] = [$"1–{DishSet.MaxName} characters."];
        }

        if (request.Description is { Length: > DishSet.MaxDescription })
        {
            errors["description"] = [$"At most {DishSet.MaxDescription} characters."];
        }

        if (request.Price is < 1 or > CookDishEndpoints.MaxPrice)
        {
            errors["price"] = [$"1–{CookDishEndpoints.MaxPrice} so'm."];
        }

        if (request.DefaultLimit is < 1 or > CookDishEndpoints.MaxLimit)
        {
            errors["defaultLimit"] = [$"Empty (no limit) or 1–{CookDishEndpoints.MaxLimit}."];
        }

        var items = request.Items ?? [];
        if (items.Count is < 1 or > DishSet.MaxKinds)
        {
            errors["items"] = [$"1–{DishSet.MaxKinds} dishes."];
        }
        else if (items.Any(item => item.Qty is < 1 or > DishSet.MaxQty))
        {
            errors["items.qty"] = [$"1–{DishSet.MaxQty} of each dish."];
        }
        else if (items.Select(item => item.DishId).Distinct().Count() != items.Count)
        {
            errors["items"] = ["A dish appears once, with its count."];
        }
        else if (items.Sum(item => item.Qty) < MinPortions)
        {
            errors["items"] = [$"At least {MinPortions} portions in a set."];
        }

        CreationRequests.Check(request.ClientRequestId, errors);
        return errors.Count > 0 ? errors : null;
    }

    /// <summary>Every dish is the cook's own (tenant filter), and none is archived unless it was in the set already.</summary>
    private static async Task<ProblemHttpResult?> CheckDishesAsync(
        IReadOnlyList<SetItemRequest> items, IReadOnlySet<long> allowedArchived, PreppaDbContext db, CancellationToken cancellationToken)
    {
        var ids = items.Select(item => item.DishId).ToList();
        var dishes = await db.Dishes.AsNoTracking().Where(dish => ids.Contains(dish.Id))
            .Select(dish => new { dish.Id, dish.Archived }).ToListAsync(cancellationToken);
        if (dishes.Count != ids.Count)
        {
            return CookProblems.BadRequest("dish_not_found", "A dish of the set is not in your catalog.");
        }

        return dishes.Any(dish => dish.Archived && !allowedArchived.Contains(dish.Id))
            ? CookProblems.BadRequest("dish_archived", "An archived dish cannot go into a set.")
            : null;
    }

    private static void Apply(DishSet set, SetRequest request)
    {
        set.Name = request.Name!.Trim();
        set.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        set.Price = request.Price;
        set.DefaultLimit = request.DefaultLimit;
    }

    private static async Task<SetResponse> ToResponseAsync(DishSet set, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
        (await ToResponsesAsync([set], db, urls, cancellationToken))[0];

    internal static async Task<List<SetResponse>> ToResponsesAsync(
        IReadOnlyList<DishSet> sets, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken)
    {
        var setIds = sets.Select(set => set.Id).ToList();
        var items = await db.DishSetItems.AsNoTracking()
            .Where(item => setIds.Contains(item.SetId))
            .Join(db.Dishes, item => item.DishId, dish => dish.Id, (item, dish) => new { item.SetId, item.Id, item.Qty, Dish = dish })
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);
        var bySet = items.ToLookup(row => row.SetId);
        return sets.Select(set =>
        {
            var composition = bySet[set.Id]
                .Select(row => new SetItemResponse(
                    row.Dish.Id, row.Dish.Name, row.Dish.Category, row.Dish.Price, row.Qty, row.Dish.Archived, urls.For(row.Dish.PhotoKey)))
                .ToList();
            var sum = composition.Sum(item => item.Price * item.Qty);
            return new SetResponse(
                set.Id, set.Name, set.Description, set.Price, set.DefaultLimit, set.Archived, urls.For(set.PhotoKey),
                composition, sum, sum - set.Price, composition.Any(item => item.Archived));
        }).ToList();
    }
}
