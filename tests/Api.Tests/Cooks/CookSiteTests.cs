using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Impersonation;
using Preppa.Api.Tests.Store;
using Preppa.Domain.Cooks;
using Preppa.Domain.Users;

namespace Preppa.Api.Tests.Cooks;

/// <summary>"Saytim" (docs/superpowers/specs/2026-12-29-cook-site.md, criteria 19–23): the API behind it.</summary>
public sealed class CookSiteTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string NewSlug() => "s" + Guid.NewGuid().ToString("N")[..20];

    private static object Body(string slug, bool enabled = true, string? about = null, string? instagram = null, string accent = "berry") =>
        new { slug, enabled, about, instagram, accent };

    private static async Task<(HttpStatusCode Status, JsonNode Body)> PutAsync(CookApi cook, object body)
    {
        using var response = await cook.Client.PutAsJsonAsync("/api/cook/site", body, Ct);
        return (response.StatusCode, JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!);
    }

    private static async Task AssertRefusedAsync(CookApi cook, object body, HttpStatusCode status, string code)
    {
        var answer = await PutAsync(cook, body);
        Assert.Equal((status, code), (answer.Status, answer.Body["code"]?.GetValue<string>()));
    }

    [Fact]
    public async Task NewCook_HasNoSite_AndAFreeNameIsSuggested()
    {
        using var cook = await CookApi.CreateAsync(fixture);
        var name = "Aziza " + NewSlug();
        await StoreApi.WriteAsync(fixture.Services, db => db.Cooks.IgnoreQueryFilters().Where(row => row.Id == cook.Cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.DisplayName, name), Ct));
        var expected = SiteSlug.Suggest(name);

        var site = await cook.GetAsync<CookSiteResponse>("/api/cook/site");
        Assert.Equal((StoreApi.HostSuffix, null, expected, false), (site.HostSuffix, site.Slug, site.Suggestion, site.Enabled));

        using var other = await CookApi.CreateAsync(fixture);
        await other.PutAsync<CookSiteResponse>("/api/cook/site", Body(expected));
        Assert.Equal(SiteSlug.Numbered(expected, 2), (await cook.GetAsync<CookSiteResponse>("/api/cook/site")).Suggestion);
    }

    [Fact]
    public async Task Saved_OpensOnItsHost_AndTurnedOff_Closes()
    {
        using var cook = await CookApi.CreateAsync(fixture);
        using var visitor = fixture.CreateClient();
        var slug = NewSlug();

        var saved = await cook.PutAsync<CookSiteResponse>("/api/cook/site", Body($" {slug.ToUpperInvariant()} ", about: " Uy\ntaomlari ", instagram: "https://instagram.com/Aziza.Osh/", accent: "plum"));

        Assert.Equal((slug, $"https://{slug}.preppa.test", true), (saved.Slug, saved.Url, saved.Enabled));
        Assert.Equal(("Uy taomlari", "aziza.osh", SiteAccent.Plum, null), (saved.About, saved.Instagram, saved.Accent, saved.SlugLockedUntil));
        Assert.Equal(saved, await cook.GetAsync<CookSiteResponse>("/api/cook/site"));
        Assert.Equal(HttpStatusCode.OK, (await StoreApi.GetAsync(visitor, slug)).Status);

        await cook.PutAsync<CookSiteResponse>("/api/cook/site", Body(slug, enabled: false));
        Assert.Equal(HttpStatusCode.NotFound, (await StoreApi.GetAsync(visitor, slug)).Status);
    }

    [Fact]
    public async Task BadFields_AreNamed()
    {
        using var cook = await CookApi.CreateAsync(fixture);

        var (status, body) = await PutAsync(cook, Body("a", about: new string('x', CookSite.MaxAbout + 1), instagram: "https://evil.example/x"));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(["about", "instagram", "slug"], body["errors"]!.AsObject().Select(error => error.Key).Order());
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(cook, Body(NewSlug(), accent: "#ff0000"))).Status);
    }

    /// <summary>Criteria 20 and 22: another cook's name, now or before, and the platform's own.</summary>
    [Fact]
    public async Task TakenOldAndReservedNames_AreRefused()
    {
        using var first = await CookApi.CreateAsync(fixture);
        using var second = await CookApi.CreateAsync(fixture);
        var (old, current) = (NewSlug(), NewSlug());
        await first.PutAsync<CookSiteResponse>("/api/cook/site", Body(old));
        await first.PutAsync<CookSiteResponse>("/api/cook/site", Body(current));

        await AssertRefusedAsync(second, Body(current), HttpStatusCode.Conflict, "slug_taken");
        await AssertRefusedAsync(second, Body(old), HttpStatusCode.Conflict, "slug_taken");
        await AssertRefusedAsync(second, Body("admin"), HttpStatusCode.BadRequest, "slug_reserved");

        async Task<SiteSlugResponse> CheckAsync(CookApi cook, string value) => await cook.GetAsync<SiteSlugResponse>($"/api/cook/site/slug?value={value}");
        Assert.Equal(new SiteSlugResponse(SiteSlugState.Taken, SiteSlug.Numbered(old, 2)), await CheckAsync(second, old));
        Assert.Equal(new SiteSlugResponse(SiteSlugState.Yours, null), await CheckAsync(first, old));
        Assert.Equal(new SiteSlugResponse(SiteSlugState.Free, null), await CheckAsync(second, NewSlug()));
        Assert.Equal((SiteSlugState.Reserved, true), await CheckAsync(second, "admin") is var reserved ? (reserved.State, reserved.Suggestion is not null) : default);
        Assert.Equal(SiteSlugState.Invalid, (await CheckAsync(second, "a")).State);
        Assert.Equal(SiteSlugState.Invalid, (await second.GetAsync<SiteSlugResponse>("/api/cook/site/slug")).State);
    }

    /// <summary>Criterion 22: the first name may be corrected at once, then once in 30 days; the other fields always.</summary>
    [Fact]
    public async Task NameChange_IsOnceIn30Days_AndAnOwnOldNameComesBack()
    {
        using var cook = await CookApi.CreateAsync(fixture);
        var (first, second) = (NewSlug(), NewSlug());
        await cook.PutAsync<CookSiteResponse>("/api/cook/site", Body(first));
        var changed = await cook.PutAsync<CookSiteResponse>("/api/cook/site", Body(second));

        Assert.InRange(changed.SlugLockedUntil!.Value, DateTimeOffset.UtcNow.AddDays(29), DateTimeOffset.UtcNow.AddDays(31));
        await AssertRefusedAsync(cook, Body(first), HttpStatusCode.Conflict, "slug_locked");
        Assert.Equal("Yangi", (await cook.PutAsync<CookSiteResponse>("/api/cook/site", Body(second, about: "Yangi"))).About);

        await StoreApi.WriteAsync(fixture.Services, db => db.CookSites.IgnoreQueryFilters().Where(site => site.CookId == cook.Cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(site => site.SlugChangedAt, DateTimeOffset.UtcNow.AddDays(-CookSite.SlugChangeDays)), Ct));
        Assert.Equal(first, (await cook.PutAsync<CookSiteResponse>("/api/cook/site", Body(first))).Slug);
        await StoreApi.WriteAsync(fixture.Services, async db => Assert.Equal(
            [second], await db.CookSiteOldSlugs.IgnoreQueryFilters().Where(old => old.CookId == cook.Cook.CookId).Select(old => old.Slug).ToListAsync(Ct)));
    }

    /// <summary>Criterion 21: one of them gets the name, the others 409; never a 500.</summary>
    [Fact]
    public async Task ManyCooksWantOneName_OneGetsIt()
    {
        var cooks = new List<CookApi>();
        for (var i = 0; i < 6; i++)
        {
            cooks.Add(await CookApi.CreateAsync(fixture));
        }

        var slug = NewSlug();
        var answers = await Task.WhenAll(cooks.Select(cook => PutAsync(cook, Body(slug))));

        Assert.Single(answers, answer => answer.Status == HttpStatusCode.OK);
        Assert.All(answers.Where(answer => answer.Status != HttpStatusCode.OK), answer =>
            Assert.Equal((HttpStatusCode.Conflict, "slug_taken"), (answer.Status, answer.Body["code"]?.GetValue<string>())));
        cooks.ForEach(cook => cook.Dispose());
    }

    /// <summary>A name in the moment its owner leaves it is not free: it becomes their old one.</summary>
    [Fact]
    public async Task NameBeingLeft_IsNotGivenToAnother()
    {
        for (var round = 0; round < 10; round++)
        {
            using var leaving = await CookApi.CreateAsync(fixture);
            using var wanting = await CookApi.CreateAsync(fixture);
            var slug = NewSlug();
            await leaving.PutAsync<CookSiteResponse>("/api/cook/site", Body(slug));

            var answers = await Task.WhenAll(PutAsync(leaving, Body(NewSlug())), PutAsync(wanting, Body(slug)));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(answer => answer.Status));
        }
    }

    [Fact]
    public async Task FirstSaveTwiceAtOnce_MakesOneSite()
    {
        using var cook = await CookApi.CreateAsync(fixture);
        var slug = NewSlug();

        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => PutAsync(cook, Body(slug))));

        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.OK, answer.Status));
    }

    /// <summary>Criterion 23: an owner acting as the cook may, and it is audited (a read-only session: ImpersonationReadOnlyTests).</summary>
    [Fact]
    public async Task OwnerActingAsTheCook_SavesIt_WithAnAuditRow()
    {
        using var cook = await CookApi.CreateAsync(fixture);
        var api = ImpersonationApi.For(fixture);
        var owner = await api.AdminAsync(AdminRole.Owner);
        var session = await api.SessionAsync(owner, cook.Cook.CookId, write: true);
        using var client = api.Client(session.Token);

        using var response = await client.PutAsJsonAsync("/api/cook/site", Body(NewSlug()), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(await api.AuditAsync(cook.Cook.CookId, "impersonation.write"));
    }

    [Fact]
    public async Task ServerWithoutSites_SaysSo()
    {
        using var cook = await CookApi.CreateAsync(fixture);
        await using var factory = new ApiFactory(fixture.ConnectionString, new Dictionary<string, string?> { ["Store:HostSuffix"] = "" });
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", CustomerApi.CookToken(fixture.Services, cook.Cook));

        Assert.Null((await client.GetFromJsonAsync<CookSiteResponse>("/api/cook/site", CookApi.Json, Ct))!.HostSuffix);
        using var refused = await client.PutAsJsonAsync("/api/cook/site", Body(NewSlug()), Ct);
        Assert.Equal((HttpStatusCode.Conflict, "sites_off"), (refused.StatusCode, JsonNode.Parse(await refused.Content.ReadAsStringAsync(Ct))!["code"]!.GetValue<string>()));
    }
}
