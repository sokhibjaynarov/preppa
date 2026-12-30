using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Store;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Admin;

/// <param name="HostSuffix">What follows the name in the address (<c>.preppa.uz</c>); null: this server has no sites.</param>
/// <param name="Slug">Null: the cook has not made a site yet.</param>
/// <param name="Suggestion">A free name made from the cook's, while there is no site.</param>
/// <param name="OldSlugs">Names the site had before, the last one first: they lead to the site and stay the cook's.</param>
public sealed record AdminCookSiteResponse(
    string? HostSuffix,
    string? Slug,
    string? Suggestion,
    string? Url,
    bool Enabled,
    string? About,
    string? Instagram,
    DateTimeOffset? UpdatedAt,
    IReadOnlyList<string> OldSlugs,
    SiteFunnel Funnel);

/// <param name="ExpectedSlug">The name the owner was looking at; null: there was no site.</param>
/// <param name="ExpectedEnabled">Whether the site was on then.</param>
public sealed record AdminCookSiteRequest(string? Slug, bool Enabled, string? Reason, string? ExpectedSlug, bool ExpectedEnabled);

/// <summary>
/// The cook card's "Sayt" tab (21-qadam, docs/superpowers/specs/2026-12-29-cook-site.md, criterion 24): the address, whether
/// it is on and how it did in the last 30 days, for support too. The owner turns it on or off and gives it another name, with
/// a reason; what the cook wrote there stays the cook's.
/// </summary>
public static class AdminCookSiteEndpoints
{
    public const string UpdateAction = "cook_site.update";

    private const int FunnelDays = 30;

    public static IEndpointRouteBuilder MapAdminCookSiteEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Admin);
        group.MapGet("cooks/{id:long}/site", GetAsync);
        group.MapPut("cooks/{id:long}/site", PutAsync).RequireAuthorization(Policies.Owner);
        return endpoints;
    }

    private static async Task<Results<Ok<AdminCookSiteResponse>, NotFound>> GetAsync(
        long id, PreppaDbContext db, PlatformStats stats, IOptions<StoreOptions> options, CancellationToken cancellationToken) =>
        await ReadAsync(id, db, stats, options.Value, cancellationToken) is { } site ? TypedResults.Ok(site) : TypedResults.NotFound();

    private static async Task<Results<Ok<AdminCookSiteResponse>, NotFound, ValidationProblem, ProblemHttpResult>> PutAsync(
        long id,
        AdminCookSiteRequest request,
        ClaimsPrincipal user,
        PreppaDbContext db,
        PlatformStats stats,
        IOptions<StoreOptions> options,
        CancellationToken cancellationToken)
    {
        if (options.Value.HostSuffix.Length == 0)
        {
            return Refused("sites_off");
        }

        var errors = new Dictionary<string, string[]>();
        var reason = request.Reason?.Trim() ?? "";
        if (reason.Length is < CookBlockEndpoints.MinReasonLength or > CookBlockEndpoints.MaxReasonLength)
        {
            errors["reason"] = [$"From {CookBlockEndpoints.MinReasonLength} to {CookBlockEndpoints.MaxReasonLength} characters."];
        }

        var slug = request.Slug?.Trim().ToLowerInvariant() ?? "";
        if (!SiteSlug.IsValid(slug))
        {
            errors["slug"] = [$"{SiteSlug.MinLength} to {SiteSlug.MaxLength} characters, a-z, 0-9 and -, from a letter to a letter or a digit, no --."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (!await ExistsAsync(db, id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        AuditLogEntry Audit(SiteSeen before, SiteSeen after) => new()
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = user.GetUserId(),
            CookId = id,
            Action = UpdateAction,
            Entity = "cook_sites",
            EntityId = id.ToString(CultureInfo.InvariantCulture),
            Before = Snapshot(before),
            After = Snapshot(after),
            Reason = reason,
        };

        var (result, _) = await CookSites.SaveAsync(
            db, id, new SiteFields(slug, request.Enabled, Look: null), stats.Now, cancellationToken,
            byOwner: new SiteSeen(request.ExpectedSlug, request.ExpectedEnabled), Audit);
        return result switch
        {
            SiteSaveResult.Saved => TypedResults.Ok(await ReadAsync(id, db, stats, options.Value, cancellationToken)),
            SiteSaveResult.SlugReserved => Refused("slug_reserved"),
            SiteSaveResult.SlugTaken => Refused("slug_taken"),
            SiteSaveResult.Changed => Refused("site_changed"),
            _ => throw new InvalidOperationException($"Unknown result {result}."),
        };
    }

    private static async Task<AdminCookSiteResponse?> ReadAsync(
        long id, PreppaDbContext db, PlatformStats stats, StoreOptions options, CancellationToken cancellationToken)
    {
        var name = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(cook => cook.Id == id)
            .Select(cook => cook.DisplayName).SingleOrDefaultAsync(cancellationToken);
        if (name is null)
        {
            return null;
        }

        var site = await db.CookSites.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleOrDefaultAsync(row => row.CookId == id, cancellationToken);
        var old = await db.CookSiteOldSlugs.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.CookId == id)
            .OrderByDescending(row => row.Id).Select(row => row.Slug).ToListAsync(cancellationToken);
        return new AdminCookSiteResponse(
            options.HostSuffix.Length == 0 ? null : options.HostSuffix,
            site?.Slug,
            site is null ? await CookSites.SuggestAsync(db, name, cancellationToken) : null,
            site is null ? null : options.UrlOf(site.Slug),
            site?.Enabled ?? false,
            site?.About,
            site?.Instagram,
            site?.UpdatedAt,
            old,
            await stats.SiteAsync(id, stats.Now, FunnelDays, cancellationToken));
    }

    private static Task<bool> ExistsAsync(PreppaDbContext db, long id, CancellationToken cancellationToken) =>
        db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(cook => cook.Id == id, cancellationToken);

    private static string Snapshot(SiteSeen site) => JsonSerializer.Serialize(new { slug = site.Slug, enabled = site.Enabled });

    /// <summary>409; the title says why, in the panel's words (<c>SiteTab.tsx</c>).</summary>
    private static ProblemHttpResult Refused(string title) => TypedResults.Problem(title: title, statusCode: StatusCodes.Status409Conflict);
}
