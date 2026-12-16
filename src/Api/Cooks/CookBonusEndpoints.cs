using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Api.Auth;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Cooks;

public sealed record BonusRequest(string? Name);

/// <param name="PhotoUrl">The optional photo (the cook's panel only; customers see the name).</param>
public sealed record BonusResponse(long Id, string Name, bool Archived, string? PhotoUrl);

/// <summary>Each dish's and set's bonuses on its last menu before a date (ids, the cook's order, archived ones left out).</summary>
public sealed record BonusDefaultsResponse(Dictionary<long, List<long>> Dishes, Dictionary<long, List<long>> Sets);

/// <summary>
/// The cook's bonus catalog (SPEC 2026-12-16 "Har bir taomga bonus" §1.4–1.6): free extras ("Non", "Salat", "Qahva")
/// with a name, an optional photo (exactly like a dish photo) and active/archived; no price, never deleted (menus and
/// orders point at them). A name is unique per cook ignoring case, archived ones included; at most 30 per cook.
/// </summary>
public static partial class CookBonusEndpoints
{
    public static IEndpointRouteBuilder MapCookBonusEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook/bonuses").RequireCookTenant();

        group.MapGet("", async (bool? archived, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
        {
            var wanted = archived ?? false;
            var bonuses = await db.BonusItems.AsNoTracking()
                .Where(bonus => bonus.Archived == wanted)
                .OrderBy(bonus => bonus.Id)
                .ToListAsync(cancellationToken);
            return TypedResults.Ok(bonuses.Select(bonus => ToResponse(bonus, urls)).ToList());
        });

        group.MapGet("{id:long}", async Task<Results<Ok<BonusResponse>, NotFound>> (
            long id, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
            await db.BonusItems.AsNoTracking().FirstOrDefaultAsync(bonus => bonus.Id == id, cancellationToken) is { } bonus
                ? TypedResults.Ok(ToResponse(bonus, urls))
                : TypedResults.NotFound());

        group.MapPost("", async Task<Results<Created<BonusResponse>, ValidationProblem, ProblemHttpResult>> (
            BonusRequest request, ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
        {
            if (Normalize(request.Name) is not { } name)
            {
                return NameProblem();
            }

            if (await TakenAsync(db, name, exceptId: null, cancellationToken) is { } taken)
            {
                return taken;
            }

            if (await db.BonusItems.CountAsync(cancellationToken) >= BonusItem.MaxPerCook)
            {
                return CookProblems.Conflict("bonus_limit", $"At most {BonusItem.MaxPerCook} bonuses.");
            }

            var bonus = new BonusItem { CookId = user.GetCookId(), Name = name };
            db.BonusItems.Add(bonus);
            if (await SaveAsync(db, cancellationToken) is { } conflict)
            {
                return conflict;
            }

            return TypedResults.Created($"/api/cook/bonuses/{bonus.Id}", ToResponse(bonus, urls));
        });

        group.MapPut("{id:long}", async Task<Results<Ok<BonusResponse>, NotFound, ValidationProblem, ProblemHttpResult>> (
            long id, BonusRequest request, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
        {
            var bonus = await db.BonusItems.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (bonus is null)
            {
                return TypedResults.NotFound();
            }

            if (Normalize(request.Name) is not { } name)
            {
                return NameProblem();
            }

            if (await TakenAsync(db, name, exceptId: id, cancellationToken) is { } taken)
            {
                return taken;
            }

            bonus.Name = name;
            if (await SaveAsync(db, cancellationToken) is { } conflict)
            {
                return conflict;
            }

            return TypedResults.Ok(ToResponse(bonus, urls));
        });

        group.MapPost("{id:long}/archive", (long id, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
            SetArchivedAsync(id, archived: true, db, urls, cancellationToken));

        group.MapPost("{id:long}/restore", (long id, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
            SetArchivedAsync(id, archived: false, db, urls, cancellationToken));

        group.MapPut("{id:long}/photo", async Task<Results<Ok<BonusResponse>, NotFound, ProblemHttpResult>> (
            long id,
            IFormFile? file,
            ClaimsPrincipal user,
            PreppaDbContext db,
            ImageUploads uploads,
            IImageStore store,
            ImageUrls urls,
            ILogger<BonusResponse> logger,
            CancellationToken cancellationToken) =>
        {
            var bonus = await db.BonusItems.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (bonus is null)
            {
                return TypedResults.NotFound();
            }

            var (key, problem) = await CookPhotos.UploadAsync(file, $"cooks/{user.GetCookId()}/bonuses", uploads, cancellationToken);
            if (problem is not null)
            {
                return problem;
            }

            var previous = bonus.PhotoKey;
            bonus.PhotoKey = key;
            await db.SaveChangesAsync(cancellationToken);
            await CookPhotos.DeleteQuietlyAsync(store, previous, logger);
            return TypedResults.Ok(ToResponse(bonus, urls));
        }).AsPhotoUpload();

        group.MapDelete("{id:long}/photo", async Task<Results<Ok<BonusResponse>, NotFound>> (
            long id, PreppaDbContext db, IImageStore store, ImageUrls urls, ILogger<BonusResponse> logger, CancellationToken cancellationToken) =>
        {
            var bonus = await db.BonusItems.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (bonus is null)
            {
                return TypedResults.NotFound();
            }

            var previous = bonus.PhotoKey;
            bonus.PhotoKey = null;
            await db.SaveChangesAsync(cancellationToken);
            await CookPhotos.DeleteQuietlyAsync(store, previous, logger);
            return TypedResults.Ok(ToResponse(bonus, urls));
        });

        endpoints.MapGroup("/api/cook/bonus-defaults").RequireCookTenant().MapGet("", async (DateOnly? date, PreppaDbContext db, CancellationToken cancellationToken) =>
        {
            var (dishes, sets) = await MenuBonuses.DefaultsAsync(db, date, cancellationToken);
            return TypedResults.Ok(new BonusDefaultsResponse(dishes, sets));
        });

        return endpoints;
    }

    /// <summary>Trimmed, inner spaces collapsed; null when empty or over <see cref="BonusItem.MaxName"/>.</summary>
    public static string? Normalize(string? name)
    {
        var value = Spaces().Replace(name ?? "", " ").Trim();
        return value.Length is > 0 and <= BonusItem.MaxName ? value : null;
    }

    private static ValidationProblem NameProblem() =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["name"] = [$"1–{BonusItem.MaxName} characters."] });

    /// <summary>409 when another bonus of the cook has the name (ignoring case): <c>bonus_archived_exists</c> if it is archived.</summary>
    private static async Task<ProblemHttpResult?> TakenAsync(PreppaDbContext db, string name, long? exceptId, CancellationToken cancellationToken)
    {
        var lowered = name.ToLowerInvariant();
        var same = await db.BonusItems.AsNoTracking()
            .Where(bonus => bonus.Name.ToLower() == lowered && bonus.Id != exceptId)
            .Select(bonus => new { bonus.Archived })
            .FirstOrDefaultAsync(cancellationToken);
        return same switch
        {
            null => null,
            { Archived: true } => CookProblems.Conflict("bonus_archived_exists", "An archived bonus has this name: restore it."),
            _ => Exists(),
        };
    }

    private static ProblemHttpResult Exists() => CookProblems.Conflict("bonus_exists", "A bonus with this name already exists.");

    /// <summary>Saves; two requests with one name at the same moment: the unique index stops the second (409).</summary>
    private static async Task<ProblemHttpResult?> SaveAsync(PreppaDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Exists();
        }
    }

    private static async Task<Results<Ok<BonusResponse>, NotFound>> SetArchivedAsync(
        long id, bool archived, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken)
    {
        var bonus = await db.BonusItems.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (bonus is null)
        {
            return TypedResults.NotFound();
        }

        bonus.Archived = archived;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToResponse(bonus, urls));
    }

    private static BonusResponse ToResponse(BonusItem bonus, ImageUrls urls) => new(bonus.Id, bonus.Name, bonus.Archived, urls.For(bonus.PhotoKey));

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
