using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Admin;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Store;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Orders;
using Preppa.Domain.Users;
using static Preppa.Api.Tests.Admin.HandoverSeed;

namespace Preppa.Api.Tests.Admin;

/// <summary>The cook card's "Sayt" tab and what "Egasini bo'shatish" does to a site (docs/superpowers/specs/2026-12-29-cook-site.md, criteria 24 and 26).</summary>
public sealed class AdminCookSiteTests(ApiPostgresFixture fixture)
{
    private const string Reason = "Birovning brendi nomi";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => fixture.Services;

    private static string NewSlug() => "s" + Guid.NewGuid().ToString("N")[..20];

    private static string PathOf(long cookId) => $"/api/admin/cooks/{cookId}/site";

    private async Task<HttpClient> AdminAsync(AdminRole role = AdminRole.Owner) =>
        fixture.CreateClient(await Owner.StatsSeed.AdminTokenAsync(Services, role));

    private async Task<AdminCookSiteResponse> GetAsync(HttpClient admin, long cookId) =>
        (await admin.GetFromJsonAsync<AdminCookSiteResponse>(PathOf(cookId), CustomerApi.Json(Services), Ct))!;

    private static object Body(string? slug, bool enabled, string? expectedSlug, bool expectedEnabled, string? reason = Reason) =>
        new { slug, enabled, reason, expectedSlug, expectedEnabled };

    private static async Task<(HttpStatusCode Status, string? Title)> PutAsync(HttpClient admin, long cookId, object body)
    {
        using var response = await admin.PutAsJsonAsync(PathOf(cookId), body, Ct);
        return (response.StatusCode, JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))?["title"]?.GetValue<string>());
    }

    [Fact]
    public async Task Owner_RenamesAndTurnsOff_WithAnAuditRow_AndTheCooksTextsStay()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var id = world.Cook.CookId;
        var old = await StoreApi.OpenAsync(Services, id, site => (site.About, site.Instagram, site.Accent, site.SlugChangedAt) = ("Uy taomlari", "aziza", SiteAccent.Plum, DateTimeOffset.UtcNow));
        using var admin = await AdminAsync();
        var slug = NewSlug();

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(admin, id, Body($" {slug.ToUpperInvariant()} ", enabled: false, old, expectedEnabled: true))).Status);

        var site = await GetAsync(admin, id);
        Assert.Equal((slug, $"https://{slug}.preppa.test", false, "Uy taomlari", "aziza"), (site.Slug, site.Url, site.Enabled, site.About, site.Instagram));
        Assert.Equal([old], site.OldSlugs);
        var row = Assert.Single(await AuditAsync(Services, id, AdminCookSiteEndpoints.UpdateAction));
        Assert.Equal(Reason, row.Reason);
        Assert.Equal((old, true), Snapshot(row.Before));
        Assert.Equal((slug, false), Snapshot(row.After));
        using var visitor = fixture.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await StoreApi.GetAsync(visitor, slug)).Status);
        await StoreApi.WriteAsync(Services, async db =>
            Assert.Equal(SiteAccent.Plum, await db.CookSites.IgnoreQueryFilters().Where(saved => saved.CookId == id).Select(saved => saved.Accent).SingleAsync(Ct)));

        // The same again changes nothing, so it leaves no row.
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(admin, id, Body(slug, enabled: false, slug, expectedEnabled: false))).Status);
        Assert.Single(await AuditAsync(Services, id, AdminCookSiteEndpoints.UpdateAction));
    }

    [Fact]
    public async Task Owner_OpensASite_ForACookWithoutOne()
    {
        var (id, name) = await OwnerlessCookAsync(fixture);
        using var admin = await AdminAsync();

        var none = await GetAsync(admin, id);
        Assert.Equal((null, null, false), (none.Slug, none.Url, none.Enabled));
        Assert.StartsWith(SiteSlug.Suggest(name)[..5], none.Suggestion, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(admin, id, Body(none.Suggestion, enabled: true, expectedSlug: null, expectedEnabled: false))).Status);
        Assert.True((await GetAsync(admin, id)).Enabled);
    }

    [Fact]
    public async Task WhatCannotBeSaved_IsRefused_AndNothingChanges()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var other = await CustomerApi.SeedWorldAsync(Services);
        var id = world.Cook.CookId;
        var slug = await StoreApi.OpenAsync(Services, id);
        var taken = await StoreApi.OpenAsync(Services, other.Cook.CookId);
        using var admin = await AdminAsync();

        Assert.Equal((HttpStatusCode.Conflict, "slug_taken"), await PutAsync(admin, id, Body(taken, true, slug, true)));
        Assert.Equal((HttpStatusCode.Conflict, "slug_reserved"), await PutAsync(admin, id, Body("admin", true, slug, true)));
        // The cook turned it off meanwhile, or took another name: the owner did not see that.
        Assert.Equal((HttpStatusCode.Conflict, "site_changed"), await PutAsync(admin, id, Body(slug, true, slug, expectedEnabled: false)));
        Assert.Equal((HttpStatusCode.Conflict, "site_changed"), await PutAsync(admin, id, Body(slug, true, NewSlug(), true)));
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(admin, id, Body("a", true, slug, true))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(admin, id, Body(slug, false, slug, true, reason: " x "))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(PathOf(long.MaxValue - 7), Ct)).StatusCode);
        Assert.Equal((slug, true), (await GetAsync(admin, id)) is var site ? (site.Slug, site.Enabled) : default);
        Assert.Empty(await AuditAsync(Services, id, AdminCookSiteEndpoints.UpdateAction));
    }

    [Fact]
    public async Task Support_OnlyLooks()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var slug = await StoreApi.OpenAsync(Services, world.Cook.CookId);
        using var support = await AdminAsync(AdminRole.Support);

        Assert.Equal(slug, (await GetAsync(support, world.Cook.CookId)).Slug);
        using var refused = await support.PutAsJsonAsync(PathOf(world.Cook.CookId), Body(slug, false, slug, true), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    /// <summary>The last 30 days with today, this cook's only; an order counts by its mark, and a cancelled one is none.</summary>
    [Fact]
    public async Task Funnel_Is30DaysOfThisCook()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var other = await CustomerApi.SeedWorldAsync(Services);
        var id = world.Cook.CookId;
        var today = TashkentTime.Today(DateTimeOffset.UtcNow);
        await StoreApi.WriteAsync(Services, async db =>
        {
            db.CookSiteDays.AddRange(
                new CookSiteDay { CookId = id, Date = today, Visits = 10, Carts = 4, CartsOpened = 3 },
                new CookSiteDay { CookId = id, Date = today.AddDays(-29), Visits = 5, Carts = 1, CartsOpened = 1 },
                new CookSiteDay { CookId = id, Date = today.AddDays(-30), Visits = 100, Carts = 100, CartsOpened = 100 },
                new CookSiteDay { CookId = other.Cook.CookId, Date = today, Visits = 1000, Carts = 1000, CartsOpened = 1000 });
            await db.SaveChangesAsync(Ct);
        });
        var orders = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            using var customer = fixture.CreateClient((await CustomerApi.CustomerAsync(Services, world)).Token);
            using var response = await CustomerApi.PlaceAsync(customer, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));
            orders.Add((await CustomerApi.ReadAsync<Preppa.Api.Customers.CustomerPlacedOrderResponse>(Services, response)).Order.Id);
        }

        // Two from the site; one of the site's was cancelled, one is not the site's.
        await StoreApi.WriteAsync(Services, async db =>
        {
            await db.Orders.IgnoreQueryFilters().Where(order => orders.Take(3).Contains(order.Id)).ExecuteUpdateAsync(set => set.SetProperty(order => order.Source, OrderSource.Site), Ct);
            await db.Orders.IgnoreQueryFilters().Where(order => order.Id == orders[0]).ExecuteUpdateAsync(set => set.SetProperty(order => order.Status, OrderStatus.Cancelled), Ct);
        });
        using var admin = await AdminAsync(AdminRole.Support);

        Assert.Equal(new SiteFunnel(15, 5, 4, 2), (await GetAsync(admin, id)).Funnel);
        Assert.Equal(new SiteFunnel(1000, 1000, 1000, 0), (await GetAsync(admin, other.Cook.CookId)).Funnel);
    }

    /// <summary>Criterion 26: the page led to the old owner's profile, so it goes with them; the name stays the kitchen's.</summary>
    [Fact]
    public async Task ReleasedOwner_TakesTheInstagram_AndTheSiteGoesOff()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var without = await CustomerApi.SeedWorldAsync(Services);
        var id = world.Cook.CookId;
        var slug = await StoreApi.OpenAsync(Services, id, site => (site.About, site.Instagram) = ("Uy taomlari", "aziza"));
        using var admin = await AdminAsync();

        foreach (var cookId in new[] { id, without.Cook.CookId })
        {
            using var released = await admin.PostAsJsonAsync($"/api/admin/cooks/{cookId}/release-owner", new { reason = Reason }, Ct);
            Assert.Equal(HttpStatusCode.OK, released.StatusCode);
        }

        var site = await GetAsync(admin, id);
        Assert.Equal((slug, false, null, "Uy taomlari"), (site.Slug, site.Enabled, site.Instagram, site.About));
        Assert.Equal((true, false), (await ClosedAsync(id), await ClosedAsync(without.Cook.CookId)));

        async Task<bool> ClosedAsync(long cookId) =>
            JsonNode.Parse(Assert.Single(await AuditAsync(Services, cookId, "cook.owner_changed")).After!)!["site_closed"]!.GetValue<bool>();
    }

    private static (string? Slug, bool Enabled) Snapshot(string? json) =>
        JsonNode.Parse(json!)! is var site ? (site["slug"]?.GetValue<string>(), site["enabled"]!.GetValue<bool>()) : default;
}
