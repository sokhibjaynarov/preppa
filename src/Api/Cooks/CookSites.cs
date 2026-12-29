using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Cooks;

/// <summary>What a cook's site is saved with, already checked.</summary>
public sealed record SiteFields(string Slug, bool Enabled, string? About, string? Instagram, SiteAccent Accent);

public enum SiteSaveResult
{
    Saved,
    SlugReserved,
    SlugTaken,

    /// <summary>The name was changed less than <see cref="CookSite.SlugChangeDays"/> days ago.</summary>
    SlugLocked,
}

/// <summary>
/// The names of the cooks' sites, unique over all cooks, and the writes of a site. A name is looked up in two tables (sites
/// and old names), so whoever takes or leaves one first locks it: the unique index of each table alone would let a second
/// cook take a name in the moment its first owner leaves it.
/// </summary>
public static class CookSites
{
    private const int NumbersTried = 20;

    /// <summary>Writes the site of the scope's cook, creating it on the first save.</summary>
    public static async Task<(SiteSaveResult Result, CookSite? Site)> SaveAsync(
        PreppaDbContext db, long cookId, SiteFields fields, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The cook first, then the names in one order: two saves never wait for each other.
        await LockAsync(db, $"cook_site:{cookId}", cancellationToken);
        var site = await db.CookSites.FirstOrDefaultAsync(row => row.CookId == cookId, cancellationToken);
        if (site?.Slug != fields.Slug)
        {
            if (SiteSlug.IsReserved(fields.Slug))
            {
                return (SiteSaveResult.SlugReserved, site);
            }

            if (site?.SlugLockedUntil(now) is not null)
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
                db.CookSiteOldSlugs.RemoveRange(await db.CookSiteOldSlugs.Where(old => old.Slug == fields.Slug).ToListAsync(cancellationToken));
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
        site.About = fields.About;
        site.Instagram = fields.Instagram;
        site.Accent = fields.Accent;
        site.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (SiteSaveResult.Saved, site);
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
