using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Http;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Cooks;

/// <param name="ClientRequestId">Read only by the creation: sent again, it changes the dish it made (<see cref="CreationRequests"/>).</param>
public sealed record DishRequest(
    string? Name, string? Description, DishCategory Category, long Price, int? DefaultLimit, Guid? ClientRequestId = null);

public sealed record DishResponse(
    long Id, string Name, string? Description, DishCategory Category, long Price, int? DefaultLimit, bool Archived, string? PhotoUrl);

/// <summary>
/// The cook's dish catalog (SPEC "Oshpaz paneli" 3): name, ingredients, price, photo, category, default portion
/// limit, active or archived. Dishes are archived, never deleted: daily menu items point at them.
/// </summary>
public static class CookDishEndpoints
{
    public const int MaxName = 100;
    public const int MaxDescription = 500;
    public const long MaxPrice = 10_000_000;
    public const int MaxLimit = 1000;

    public static IEndpointRouteBuilder MapCookDishEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook/dishes").RequireCookTenant();

        group.MapGet("", async (bool? archived, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
        {
            var wanted = archived ?? false;
            var dishes = await db.Dishes.AsNoTracking()
                .Where(dish => dish.Archived == wanted)
                .OrderBy(dish => dish.Category).ThenBy(dish => dish.Name)
                .ToListAsync(cancellationToken);
            return TypedResults.Ok(dishes.Select(dish => ToResponse(dish, urls)).ToList());
        });

        group.MapGet("{id:long}", async Task<Results<Ok<DishResponse>, NotFound>> (
            long id, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
            await db.Dishes.AsNoTracking().FirstOrDefaultAsync(dish => dish.Id == id, cancellationToken) is { } dish
                ? TypedResults.Ok(ToResponse(dish, urls))
                : TypedResults.NotFound());

        group.MapPost("", async Task<Results<Created<DishResponse>, Ok<DishResponse>, ValidationProblem, ProblemHttpResult>> (
            DishRequest request, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
        {
            if (Validate(request) is { } errors)
            {
                return TypedResults.ValidationProblem(errors);
            }

            if (await RepeatAsync(request, db, cancellationToken) is { } repeated)
            {
                return TypedResults.Ok(ToResponse(repeated, urls));
            }

            if (await RowLimits.NewDishAsync(db, cancellationToken) is { } limit)
            {
                return limit;
            }

            var dish = new Dish { CookId = user.GetCookId(), Name = request.Name!.Trim(), ClientRequestId = request.ClientRequestId };
            Apply(dish, request);
            db.Dishes.Add(dish);
            return await CreationRequests.SaveNewAsync(db, cancellationToken)
                ? TypedResults.Created($"/api/cook/dishes/{dish.Id}", ToResponse(dish, urls))
                : TypedResults.Ok(ToResponse((await RepeatAsync(request, db, cancellationToken))!, urls));
        });

        group.MapPut("{id:long}", async Task<Results<Ok<DishResponse>, NotFound, ValidationProblem>> (
            long id, DishRequest request, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
        {
            if (Validate(request) is { } errors)
            {
                return TypedResults.ValidationProblem(errors);
            }

            var dish = await db.Dishes.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (dish is null)
            {
                return TypedResults.NotFound();
            }

            Apply(dish, request);
            await db.SaveChangesAsync(cancellationToken);
            return TypedResults.Ok(ToResponse(dish, urls));
        });

        group.MapPost("{id:long}/archive", (long id, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
            SetArchivedAsync(id, archived: true, db, urls, cancellationToken));

        group.MapPost("{id:long}/restore", (long id, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
            SetArchivedAsync(id, archived: false, db, urls, cancellationToken));

        group.MapPut("{id:long}/photo", async Task<Results<Ok<DishResponse>, NotFound, ProblemHttpResult>> (
            long id,
            IFormFile? file,
            ClaimsPrincipal user,
            PreppaDbContext db,
            ImageUploads uploads,
            IImageStore store,
            ImageUrls urls,
            ILogger<DishResponse> logger,
            CancellationToken cancellationToken) =>
        {
            var dish = await db.Dishes.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (dish is null)
            {
                return TypedResults.NotFound();
            }

            var (key, problem) = await CookPhotos.UploadAsync(file, $"cooks/{user.GetCookId()}/dishes", uploads, cancellationToken);
            if (problem is not null)
            {
                return problem;
            }

            var previous = dish.PhotoKey;
            dish.PhotoKey = key;
            await db.SaveChangesAsync(cancellationToken);
            await CookPhotos.DeleteQuietlyAsync(store, previous, logger);
            return TypedResults.Ok(ToResponse(dish, urls));
        }).AsPhotoUpload();

        group.MapDelete("{id:long}/photo", async Task<Results<Ok<DishResponse>, NotFound>> (
            long id, PreppaDbContext db, IImageStore store, ImageUrls urls, ILogger<DishResponse> logger, CancellationToken cancellationToken) =>
        {
            var dish = await db.Dishes.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (dish is null)
            {
                return TypedResults.NotFound();
            }

            var previous = dish.PhotoKey;
            dish.PhotoKey = null;
            await db.SaveChangesAsync(cancellationToken);
            await CookPhotos.DeleteQuietlyAsync(store, previous, logger);
            return TypedResults.Ok(ToResponse(dish, urls));
        });

        return endpoints;
    }

    /// <summary>The dish an earlier try of this request made, with what the form says now; null when there is none.</summary>
    private static async Task<Dish?> RepeatAsync(DishRequest request, PreppaDbContext db, CancellationToken cancellationToken)
    {
        if (request.ClientRequestId is not { } requestId
            || await db.Dishes.FirstOrDefaultAsync(row => row.ClientRequestId == requestId, cancellationToken) is not { } dish)
        {
            return null;
        }

        Apply(dish, request);
        await db.SaveChangesAsync(cancellationToken);
        return dish;
    }

    private static async Task<Results<Ok<DishResponse>, NotFound, ProblemHttpResult>> SetArchivedAsync(
        long id, bool archived, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken)
    {
        var dish = await db.Dishes.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (dish is null)
        {
            return TypedResults.NotFound();
        }

        if (dish.Archived && !archived && await RowLimits.RestoredDishAsync(db, cancellationToken) is { } limit)
        {
            return limit;
        }

        dish.Archived = archived;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToResponse(dish, urls));
    }

    private static Dictionary<string, string[]>? Validate(DishRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Name?.Trim() is not { Length: > 0 and <= MaxName })
        {
            errors["name"] = [$"1–{MaxName} characters."];
        }

        if (request.Description is { Length: > MaxDescription })
        {
            errors["description"] = [$"At most {MaxDescription} characters."];
        }

        if (request.Price is < 0 or > MaxPrice)
        {
            errors["price"] = [$"0–{MaxPrice} so'm."];
        }

        if (request.DefaultLimit is < 1 or > MaxLimit)
        {
            errors["defaultLimit"] = [$"Empty (no limit) or 1–{MaxLimit}."];
        }

        if (!Enum.IsDefined(request.Category))
        {
            errors["category"] = ["Unknown category."];
        }

        CreationRequests.Check(request.ClientRequestId, errors);
        return errors.Count > 0 ? errors : null;
    }

    private static void Apply(Dish dish, DishRequest request)
    {
        dish.Name = request.Name!.Trim();
        dish.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        dish.Category = request.Category;
        dish.Price = request.Price;
        dish.DefaultLimit = request.DefaultLimit;
    }

    private static DishResponse ToResponse(Dish dish, ImageUrls urls) => new(
        dish.Id, dish.Name, dish.Description, dish.Category, dish.Price, dish.DefaultLimit, dish.Archived, urls.For(dish.PhotoKey));
}
