using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Store;

/// <summary>The site a request came to.</summary>
/// <param name="Paused">The platform suspended the cook: the site says so and shows nothing else.</param>
public sealed record StoreSite(long CookId, string Slug, bool Paused);

/// <summary>
/// Which cook's site a host is. The one place that knows it: a cook is never taken from a path, a query or a body, and a
/// domain of the cook's own (a later stage) is added here.
/// </summary>
public sealed class StoreSites(StoreCache cache, IOptions<StoreOptions> options)
{
    /// <summary>Null: no such site, or it is off. The two are not told apart.</summary>
    public async Task<StoreSite?> FindAsync(HostString host, CancellationToken cancellationToken) =>
        SlugOf(host) is { } slug
            ? await cache.GetAsync($"site {slug}", (services, token) => LoadAsync(services, slug, token), cancellationToken)
            : null;

    /// <summary>An answer about the site's cook, read as a visitor (<see cref="CookTenant.SetVisitor"/>) and kept for a moment.</summary>
    /// <param name="what">Names the answer among the cook's.</param>
    public Task<T> ReadAsync<T>(StoreSite site, string what, Func<PreppaDbContext, IServiceProvider, CancellationToken, Task<T>> read, CancellationToken cancellationToken) =>
        cache.GetAsync(
            $"cook {site.CookId} {what}",
            (services, token) =>
            {
                services.GetRequiredService<CookTenant>().SetVisitor(site.CookId);
                return read(services.GetRequiredService<PreppaDbContext>(), services, token);
            },
            cancellationToken);

    /// <summary>A visitor writes: never kept, but within the same few connections as the reads.</summary>
    public Task<T> WriteAsync<T>(StoreSite site, Func<PreppaDbContext, CancellationToken, Task<T>> write) =>
        cache.RunAsync((services, token) =>
        {
            services.GetRequiredService<CookTenant>().SetVisitor(site.CookId);
            return write(services.GetRequiredService<PreppaDbContext>(), token);
        });

    /// <summary>
    /// The address of the site that had this host's name before its cook chose another one; null: there is none, or it is off.
    /// </summary>
    public async Task<string?> MovedToAsync(HostString host, CancellationToken cancellationToken) =>
        SlugOf(host) is { } slug && await cache.GetAsync($"moved {slug}", (services, token) => LoadMovedAsync(services, slug, token), cancellationToken) is { } now
            ? options.Value.UrlOf(now)
            : null;

    private string? SlugOf(HostString host)
    {
        var suffix = options.Value.HostSuffix;
        var name = host.Host.ToLowerInvariant();
        if (suffix.Length == 0 || !name.EndsWith(suffix, StringComparison.Ordinal))
        {
            return null;
        }

        var slug = name[..^suffix.Length];
        return SiteSlug.IsValid(slug) && !SiteSlug.IsReserved(slug) ? slug : null;
    }

    private static Task<StoreSite?> LoadAsync(IServiceProvider services, string slug, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<PreppaDbContext>();
        return db.CookSites.IgnoreQueryFilters([TenantFilter.Name]).Where(site => site.Slug == slug && site.Enabled)
            .Join(
                db.Cooks.IgnoreQueryFilters([TenantFilter.Name]), site => site.CookId, cook => cook.Id,
                (site, cook) => new StoreSite(site.CookId, site.Slug, cook.Status == CookStatus.Suspended))
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static Task<string?> LoadMovedAsync(IServiceProvider services, string slug, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<PreppaDbContext>();
        return db.CookSiteOldSlugs.IgnoreQueryFilters([TenantFilter.Name]).Where(old => old.Slug == slug)
            .Join(
                db.CookSites.IgnoreQueryFilters([TenantFilter.Name]).Where(site => site.Enabled), old => old.CookId, site => site.CookId,
                (old, site) => site.Slug)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
