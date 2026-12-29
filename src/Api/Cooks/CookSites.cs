using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Cooks;

/// <summary>What a cook's site is saved with, already checked.</summary>
/// <param name="Look">Null: as it is. The platform's owner changes only the name and whether the site is on.</param>
public sealed record SiteFields(string Slug, bool Enabled, SiteLook? Look);

/// <summary>What the cook says on the site, and its color.</summary>
public sealed record SiteLook(string? About, string? Instagram, SiteAccent Accent);

/// <summary>What the platform's owner saw when they changed a cook's site; no site yet: a null name.</summary>
public sealed record SiteSeen(string? Slug, bool Enabled);

public enum SiteSaveResult
{
    Saved,
    SlugReserved,
    SlugTaken,

    /// <summary>The name was changed less than <see cref="CookSite.SlugChangeDays"/> days ago.</summary>
    SlugLocked,

    /// <summary>It is no longer what the owner saw (<see cref="SiteSeen"/>).</summary>
    Changed,
}

/// <summary>
/// The names of the cooks' sites, unique over all cooks, and the writes of a site. A name is looked up in two tables (sites
/// and old names), so whoever takes or leaves one first locks it: the unique index of each table alone would let a second
/// cook take a name in the moment its first owner leaves it.
/// </summary>
public static class CookSites
{
    private const int NumbersTried = 20;

    /// <summary>Writes a cook's site, creating it on the first save.</summary>
    /// <param name="byOwner">
    /// The platform's owner writes it: a name may change at any time, and nothing is written over what they did not see.
    /// Null: the cook.
    /// </param>
    /// <param name="audit">The audit row of a write that changes something, from the site before (null: none) and after.</param>
    public static async Task<(SiteSaveResult Result, CookSite? Site)> SaveAsync(
        PreppaDbContext db, long cookId, SiteFields fields, DateTimeOffset now, CancellationToken cancellationToken,
        SiteSeen? byOwner = null, Func<SiteSeen, SiteSeen, AuditLogEntry>? audit = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The cook first, then the names in one order: two saves never wait for each other.
        await LockAsync(db, $"cook_site:{cookId}", cancellationToken);
        var site = await db.CookSites.IgnoreQueryFilters([TenantFilter.Name]).FirstOrDefaultAsync(row => row.CookId == cookId, cancellationToken);
        var before = new SiteSeen(site?.Slug, site?.Enabled ?? false);
        if (byOwner is not null && byOwner != before)
        {
            return (SiteSaveResult.Changed, site);
        }

        if (site?.Slug != fields.Slug)
        {
            if (SiteSlug.IsReserved(fields.Slug))
            {
                return (SiteSaveResult.SlugReserved, site);
            }

            if (byOwner is null && site?.SlugLockedUntil(now) is not null)
            {
                return (SiteSaveResult.SlugLocked, site);
            }

            string[] names = site is null ? [fields.Slug] : [fields.Slug, site.Slug];
            foreach (var name in names.Order(StringComparer.Ordinal))
            {
                await LockAsync(db, $"site_slug:{name}", cancellationToken);
            }

            if ((await OwnersAsync(db, [fields.Slug], cancellationToken)).TryGetValue(fields.Slug, out var owner) && owner != cookId)
            {
                return (SiteSaveResult.SlugTaken, site);
            }

            if (site is not null)
            {
                // Back to a name they had: it is the site's again, not an old one.
                db.CookSiteOldSlugs.RemoveRange(await db.CookSiteOldSlugs.IgnoreQueryFilters([TenantFilter.Name])
                    .Where(old => old.CookId == cookId && old.Slug == fields.Slug).ToListAsync(cancellationToken));
                db.CookSiteOldSlugs.Add(new CookSiteOldSlug { CookId = cookId, Slug = site.Slug });
                site.SlugChangedAt = now;
            }
        }

        if (site is null)
        {
            site = new CookSite { CookId = cookId, Slug = fields.Slug };
            db.CookSites.Add(site);
        }

        site.Slug = fields.Slug;
        site.Enabled = fields.Enabled;
        if (fields.Look is { } look)
        {
            (site.About, site.Instagram, site.Accent) = (look.About, look.Instagram, look.Accent);
        }

        site.UpdatedAt = now;
        var after = new SiteSeen(site.Slug, site.Enabled);
        if (audit is not null && after != before)
        {
            db.AuditLog.Add(audit(before, after));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (SiteSaveResult.Saved, site);
    }

    /// <summary>
    /// Turns a cook's site off and takes its Instagram away, inside the caller's transaction: the cook has no owner any more,
    /// and the page led to that person's profile. The name stays the kitchen's. False: there was nothing to turn off.
    /// </summary>
    public static async Task<bool> CloseAsync(PreppaDbContext db, long cookId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await LockAsync(db, $"cook_site:{cookId}", cancellationToken);
        return await db.CookSites.IgnoreQueryFilters([TenantFilter.Name])
            .Where(site => site.CookId == cookId && (site.Enabled || site.Instagram != null))
            .ExecuteUpdateAsync(set => set
                .SetProperty(site => site.Enabled, false)
                .SetProperty(site => site.Instagram, (string?)null)
                .SetProperty(site => site.UpdatedAt, now), cancellationToken) > 0;
    }

    /// <summary>The first free name made from <paramref name="text"/>; null when every number tried is taken.</summary>
    public static async Task<string?> SuggestAsync(PreppaDbContext db, string text, CancellationToken cancellationToken)
    {
        var name = SiteSlug.Suggest(text);
        List<string> names = [name, .. Enumerable.Range(2, NumbersTried).Select(number => SiteSlug.Numbered(name, number))];
        var taken = await OwnersAsync(db, names, cancellationToken);
        return names.Find(candidate => !taken.ContainsKey(candidate));
    }

    /// <summary>Whose each name is, now or before; a free one is not there.</summary>
    public static async Task<Dictionary<string, long>> OwnersAsync(
        PreppaDbContext db, IReadOnlyCollection<string> slugs, CancellationToken cancellationToken) =>
        await db.CookSites.IgnoreQueryFilters([TenantFilter.Name]).Where(site => slugs.Contains(site.Slug))
            .Select(site => new { site.Slug, site.CookId })
            .Concat(db.CookSiteOldSlugs.IgnoreQueryFilters([TenantFilter.Name]).Where(old => slugs.Contains(old.Slug))
                .Select(old => new { old.Slug, old.CookId }))
            .ToDictionaryAsync(row => row.Slug, row => row.CookId, cancellationToken);

    private static Task<int> LockAsync(PreppaDbContext db, string key, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
}
