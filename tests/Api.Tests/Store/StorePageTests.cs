using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;

namespace Preppa.Api.Tests.Store;

/// <summary>
/// The HTML of a cook's site, as the programs that make a link's preview read it: without JavaScript (criteria 2, 3, 7 and 22
/// of docs/superpowers/specs/2026-12-29-cook-site.md).
/// </summary>
public sealed partial class StorePageTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task HomePage_NamesTheCookInItsHead()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await SetCookAsync(world.Cook.CookId, "Aziza oshxonasi", "cooks/aziza.webp");
        var slug = await StoreApi.OpenAsync(Services, world.Cook.CookId, site => (site.About, site.Accent) = ("Uy taomlari", SiteAccent.Teal));

        var (status, html, response) = await PageAsync(slug, "/");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("text/html; charset=utf-8", response.Content.Headers.ContentType!.ToString());
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Equal("Aziza oshxonasi: menyu va narxlar", Between(html, "<title>", "</title>"));
        Assert.Equal(("Uy taomlari", "Aziza oshxonasi", "Uy taomlari"), (Meta(html, "description"), Meta(html, "og:title"), Meta(html, "og:description")));
        Assert.EndsWith("/cooks/aziza.webp", Meta(html, "og:image"), StringComparison.Ordinal);
        Assert.StartsWith("https://", Meta(html, "og:image"), StringComparison.Ordinal);
        Assert.Equal($"https://{slug}.preppa.test/", Meta(html, "og:url"));
        Assert.Contains($"<link rel=\"canonical\" href=\"https://{slug}.preppa.test/\">", html, StringComparison.Ordinal);

        // What web/miniapp/vite.store.config.ts builds and src/store reads.
        Assert.Contains("<script type=\"module\" src=\"/store.js\"></script>", html, StringComparison.Ordinal);
        Assert.Contains("<link rel=\"stylesheet\" href=\"/store.css\">", html, StringComparison.Ordinal);
        Assert.Contains("<html lang=\"uz\" data-accent=\"teal\">", html, StringComparison.Ordinal);
        Assert.Contains("<div id=\"root\"><header class=\"store-head\"><h1 class=\"store-name\">Aziza oshxonasi</h1>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DishPage_HasTheDishItsPriceAndPhoto_InTheBrowsersLanguage()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var slug = await StoreApi.OpenAsync(Services, world.Cook.CookId);
        await StoreApi.WriteAsync(Services, db => db.Dishes.IgnoreQueryFilters().Where(dish => dish.Id == world.PlovDishId)
            .ExecuteUpdateAsync(set => set.SetProperty(dish => dish.PhotoKey, "dishes/plov.webp").SetProperty(dish => dish.Description, "Devzira guruchidan"), Ct));

        var (status, html, _) = await PageAsync(slug, $"/t/{world.PlovDishId}");
        var (_, russian, _) = await PageAsync(slug, $"/t/{world.PlovDishId}", "ru-RU,ru;q=0.9,en;q=0.8");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(("Plov, 30 000 so'm", "Devzira guruchidan"), (Meta(html, "og:title"), Meta(html, "og:description")));
        Assert.EndsWith("/dishes/plov.webp", Meta(html, "og:image"), StringComparison.Ordinal);
        Assert.Equal($"https://{slug}.preppa.test/t/{world.PlovDishId}", Meta(html, "og:url"));
        Assert.Equal("Plov, 30 000 сум", Meta(russian, "og:title"));
        Assert.Contains("<html lang=\"ru\"", russian, StringComparison.Ordinal);
    }

    /// <summary>Criterion 7: a cook's words are text, in an element and in an attribute.</summary>
    [Fact]
    public async Task WhatACookWrote_IsEscaped()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await SetCookAsync(world.Cook.CookId, "<script>alert(1)</script>", null);
        var slug = await StoreApi.OpenAsync(Services, world.Cook.CookId, site => site.About = "\" onload='x' <b>&");

        var (_, html, _) = await PageAsync(slug, "/");

        Assert.Equal("\" onload='x' <b>&", Meta(html, "description"));
        Assert.DoesNotContain("<script>alert", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("\" onload", html, StringComparison.Ordinal);
        Assert.Single(Scripts().Matches(html));
    }

    /// <summary>Criterion 2: the page does not tell whether there is such a cook.</summary>
    [Fact]
    public async Task UnknownClosedAndReservedNames_AreTheSamePage()
    {
        var closed = await ApiSeed.SeedCookAsync(Services);
        var closedSlug = await StoreApi.OpenAsync(Services, closed.CookId, site => site.Enabled = false);
        await AddOldSlugAsync(closed.CookId, $"old-{closed.CookId}");

        var pages = new List<(HttpStatusCode, string)>();
        foreach (var slug in new[] { "nobody-has-this", closedSlug, $"old-{closed.CookId}", "admin", "api" })
        {
            var (status, html, _) = await PageAsync(slug, "/");
            pages.Add((status, html));
        }

        var (only, page) = Assert.Single(pages.Distinct());
        Assert.Equal(HttpStatusCode.NotFound, only);
        Assert.Contains("Bunday sayt yo&#39;q", page, StringComparison.Ordinal);
        Assert.Contains("noindex", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APageTheSiteDoesNotHave_Is404_ButStillTheSite()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var other = await CustomerApi.SeedWorldAsync(Services);
        var slug = await StoreApi.OpenAsync(Services, world.Cook.CookId);

        foreach (var path in new[] { "/t/999999999", $"/t/{other.PlovDishId}", "/t/x", "/t/99999999999999999999", "/wp-login.php", "/store-page/" })
        {
            var (status, html, _) = await PageAsync(slug, path);
            Assert.True(status == HttpStatusCode.NotFound, $"{path}: {status}");
            Assert.Contains("/store.js", html, StringComparison.Ordinal);
            Assert.Contains("noindex", html, StringComparison.Ordinal);
            Assert.DoesNotContain("canonical", html, StringComparison.Ordinal);
        }
    }

    /// <summary>Reloaded or opened from a bookmark, the cart is there: what is in it, only the visitor's browser knows.</summary>
    [Fact]
    public async Task CartPage_IsTheSite_AndNamesTheHomePageAsItsOwn()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var slug = await StoreApi.OpenAsync(Services, world.Cook.CookId);

        var (status, html, _) = await PageAsync(slug, "/savat?day=2026-12-30");
        var (_, home, _) = await PageAsync(slug, "/");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(home, html);
    }

    /// <summary>Criterion 3.</summary>
    [Fact]
    public async Task SuspendedCook_Is503WithoutTheirName()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await SetCookAsync(world.Cook.CookId, "Yashirin oshpaz", null, CookStatus.Suspended);
        var slug = await StoreApi.OpenAsync(Services, world.Cook.CookId);

        var (status, html, _) = await PageAsync(slug, $"/t/{world.PlovDishId}");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Contains("vaqtincha", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Yashirin", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Plov", html, StringComparison.Ordinal);
    }

    /// <summary>Criterion 22: a link with the old name goes on working, with its page and what Instagram added to it.</summary>
    [Fact]
    public async Task OldName_LeadsToTheNewOne()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var slug = await StoreApi.OpenAsync(Services, cook.CookId);
        await AddOldSlugAsync(cook.CookId, $"old-{cook.CookId}");

        var (status, _, response) = await PageAsync($"old-{cook.CookId}", "/t/12?fbclid=a%20b");
        var (_, _, outside) = await PageAsync($"old-{cook.CookId}", "//evil.example/x");

        Assert.Equal(HttpStatusCode.Redirect, status);
        Assert.Equal($"https://{slug}.preppa.test/t/12?fbclid=a%20b", response.Headers.Location!.OriginalString);
        Assert.Equal($"{slug}.preppa.test", outside.Headers.Location!.Host);
    }

    [Fact]
    public async Task Head_IsAnsweredLikeGet()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var slug = await StoreApi.OpenAsync(Services, cook.CookId);
        using var visitor = Visitor();
        using var request = new HttpRequestMessage(HttpMethod.Head, $"https://{slug}.preppa.test/store-page/");
        using var response = await visitor.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<(HttpStatusCode Status, string Html, HttpResponseMessage Response)> PageAsync(string slug, string path, string? languages = null)
    {
        using var visitor = Visitor();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://{slug}.preppa.test/store-page{path}");
        if (languages is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept-Language", languages);
        }

        var response = await visitor.SendAsync(request, Ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct), response);
    }

    private HttpClient Visitor() => fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private Task SetCookAsync(long cookId, string name, string? photoKey, CookStatus status = CookStatus.Active) => StoreApi.WriteAsync(Services, db =>
        db.Cooks.IgnoreQueryFilters().Where(cook => cook.Id == cookId).ExecuteUpdateAsync(
            set => set.SetProperty(cook => cook.DisplayName, name).SetProperty(cook => cook.PhotoKey, photoKey).SetProperty(cook => cook.Status, status), Ct));

    private Task AddOldSlugAsync(long cookId, string slug) => StoreApi.WriteAsync(Services, db =>
    {
        db.CookSiteOldSlugs.Add(new CookSiteOldSlug { CookId = cookId, Slug = slug });
        return db.SaveChangesAsync(Ct);
    });

    private static string Meta(string html, string name) =>
        WebUtility.HtmlDecode(Regex.Match(html, $"<meta (?:name|property)=\"{Regex.Escape(name)}\" content=\"([^\"]*)\">").Groups[1].Value);

    private static string Between(string text, string start, string end)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal) + start.Length;
        return text[from..text.IndexOf(end, from, StringComparison.Ordinal)];
    }

    [GeneratedRegex("<script")]
    private static partial Regex Scripts();
}
