using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Preppa.Api.Auth;
using Preppa.Api.Store;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Cooks;

/// <param name="HostSuffix">What follows the name in the address (<c>.preppa.uz</c>); null: this server has no sites, the panel hides them.</param>
/// <param name="Slug">Null until the first save.</param>
/// <param name="Suggestion">A free name made from the cook's, until the first save.</param>
/// <param name="Url">The site's address, also while it is off.</param>
/// <param name="SlugLockedUntil">When the name may be changed again; null: now.</param>
public sealed record CookSiteResponse(
    string? HostSuffix,
    string? Slug,
    string? Suggestion,
    string? Url,
    bool Enabled,
    string? About,
    string? Instagram,
    SiteAccent Accent,
    DateTimeOffset? SlugLockedUntil);

/// <param name="Instagram">A username, with <c>@</c> or not, or a link to the profile.</param>
public sealed record CookSiteRequest(string? Slug, bool Enabled, string? About, string? Instagram, SiteAccent Accent);

public enum SiteSlugState
{
    Free,

    /// <summary>The cook's own, now or before.</summary>
    Yours,
    Taken,
    Reserved,
    Invalid,
}

/// <param name="Suggestion">A free name like the typed one, when that cannot be used.</param>
public sealed record SiteSlugResponse(SiteSlugState State, string? Suggestion);

/// <summary>"Saytim" (21-qadam): the cook's own public site, its name, texts and color. Off until the cook turns it on.</summary>
public static class CookSiteEndpoints
{
    public static IEndpointRouteBuilder MapCookSiteEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook/site").RequireCookTenant();
        group.MapGet("", GetAsync);
        group.MapPut("", PutAsync);
        group.MapGet("slug", SlugAsync);
        return endpoints;
    }

    private static async Task<Ok<CookSiteResponse>> GetAsync(
        ClaimsPrincipal user, PreppaDbContext db, IOptions<StoreOptions> options, TimeProvider time, CancellationToken cancellationToken)
    {
        if (await db.CookSites.AsNoTracking().FirstOrDefaultAsync(cancellationToken) is { } site)
        {
            return TypedResults.Ok(ToResponse(site, options.Value, time.GetUtcNow()));
        }

        var suggestion = await CookSites.SuggestAsync(db, await NameAsync(db, user, cancellationToken), cancellationToken);
        return TypedResults.Ok(new CookSiteResponse(
            HostSuffix(options.Value), Slug: null, suggestion, Url: null, Enabled: false, About: null, Instagram: null, SiteAccent.Berry, SlugLockedUntil: null));
    }

    private static async Task<Results<Ok<CookSiteResponse>, ValidationProblem, ProblemHttpResult>> PutAsync(
        CookSiteRequest request, ClaimsPrincipal user, PreppaDbContext db, IOptions<StoreOptions> options, TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (options.Value.HostSuffix.Length == 0)
        {
            return CookProblems.Conflict("sites_off", "This server has no sites.");
        }

        var errors = new Dictionary<string, string[]>();
        var slug = request.Slug?.Trim().ToLowerInvariant() ?? "";
        if (!SiteSlug.IsValid(slug))
        {
            errors["slug"] = [$"{SiteSlug.MinLength} to {SiteSlug.MaxLength} characters, a-z, 0-9 and -, from a letter to a letter or a digit, no --."];
        }

        var about = SingleLine.Of(request.About);
        if (about is { Length: > CookSite.MaxAbout })
        {
            errors["about"] = [$"At most {CookSite.MaxAbout} characters."];
        }

        var instagram = string.IsNullOrWhiteSpace(request.Instagram) ? null : InstagramName.Normalize(request.Instagram);
        if (instagram is null && !string.IsNullOrWhiteSpace(request.Instagram))
        {
            errors["instagram"] = ["An Instagram username or a link to the profile."];
        }

        if (!Enum.IsDefined(request.Accent))
        {
            errors["accent"] = [$"One of {string.Join(", ", Enum.GetNames<SiteAccent>())}."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var now = time.GetUtcNow();
        var (result, site) = await CookSites.SaveAsync(
            db, user.GetCookId(), new SiteFields(slug, request.Enabled, new SiteLook(about, instagram, request.Accent)), now, cancellationToken);
        return result switch
        {
            SiteSaveResult.Saved => TypedResults.Ok(ToResponse(site!, options.Value, now)),
            SiteSaveResult.SlugReserved => CookProblems.BadRequest("slug_reserved", "This name is kept for the platform."),
            SiteSaveResult.SlugTaken => CookProblems.Conflict("slug_taken", "Another cook has this name."),
            SiteSaveResult.SlugLocked => CookProblems.Conflict(
                "slug_locked", "The name was changed a short time ago.", ("lockedUntil", site!.SlugLockedUntil(now))),
            _ => throw new InvalidOperationException($"Unknown result {result}."),
        };
    }

    /// <summary>Whether the typed name can be used, before the form is saved; the save checks again.</summary>
    private static async Task<Ok<SiteSlugResponse>> SlugAsync(
        string? value, ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken)
    {
        var slug = value?.Trim().ToLowerInvariant() ?? "";
        var state = SiteSlugState.Invalid;
        if (SiteSlug.IsValid(slug))
        {
            state = (await CookSites.OwnersAsync(db, [slug], cancellationToken)).TryGetValue(slug, out var owner)
                ? owner == user.GetCookId() ? SiteSlugState.Yours : SiteSlugState.Taken
                : SiteSlug.IsReserved(slug) ? SiteSlugState.Reserved : SiteSlugState.Free;
        }

        var text = slug.Length > 0 ? slug : await NameAsync(db, user, cancellationToken);
        return TypedResults.Ok(new SiteSlugResponse(
            state, state is SiteSlugState.Free or SiteSlugState.Yours ? null : await CookSites.SuggestAsync(db, text, cancellationToken)));
    }

    private static Task<string> NameAsync(PreppaDbContext db, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var cookId = user.GetCookId();
        return db.Cooks.Where(cook => cook.Id == cookId).Select(cook => cook.DisplayName).SingleAsync(cancellationToken);
    }

    private static string? HostSuffix(StoreOptions options) => options.HostSuffix.Length == 0 ? null : options.HostSuffix;

    private static CookSiteResponse ToResponse(CookSite site, StoreOptions options, DateTimeOffset now) => new(
        HostSuffix(options), site.Slug, Suggestion: null, options.UrlOf(site.Slug), site.Enabled, site.About, site.Instagram, site.Accent,
        site.SlugLockedUntil(now));
}
