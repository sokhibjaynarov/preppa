using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Cooks;
using Oshpazim.Domain;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Cooks;

/// <summary>Independent review of step 17 (PR #28): what the author's tests did not probe.</summary>
public sealed class SetReviewTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    private static DateOnly Tomorrow => TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(1);

    /// <summary>Two parallel saves of one set (a double tap, two devices): never a 5xx, and the set ends with one whole composition.</summary>
    [Fact]
    public async Task ParallelPutOfOneSet_NeverAnswers5xx_AndKeepsOneWholeComposition()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await MenuSetsTests.CatalogAsync(api);
        var bodies = new[]
        {
            SetEndpointsTests.SetBody("A", 40_000, (c.Palov, 1), (c.Bread, 2)),
            SetEndpointsTests.SetBody("B", 41_000, (c.Palov, 2), (c.Salad, 1)),
        };

        for (var round = 0; round < 6; round++)
        {
            using var start = new Barrier(6);
            var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Task.Run(async () =>
            {
                start.SignalAndWait(Ct);
                using var response = await api.Client.PutAsJsonAsync($"/api/cook/sets/{c.SetA}", bodies[i % 2], CookApi.Json, Ct);
                return response.StatusCode;
            })));

            Assert.DoesNotContain(responses, status => (int)status >= 500);
            var set = await api.GetAsync<SetResponse>($"/api/cook/sets/{c.SetA}");
            var composition = set.Items.Select(item => (item.DishId, item.Qty)).Order().ToList();
            Assert.True(
                composition.SequenceEqual(new[] { (c.Palov, 1), (c.Bread, 2) }.Order())
                || composition.SequenceEqual(new[] { (c.Palov, 2), (c.Salad, 1) }.Order()),
                "a mixed composition");
        }
    }

    /// <summary>Another cook's set id on a menu write: a refusal, never a row (SPEC "Tenant isolation").</summary>
    [Fact]
    public async Task ForeignSetId_OnMenuCreate_Put_AndAddItem_IsRefused_NothingWritten()
    {
        using var victim = await CookApi.CreateAsync(fixture);
        var theirs = await MenuSetsTests.CatalogAsync(victim);
        using var cook = await CookApi.CreateAsync(fixture);
        var mine = await MenuSetsTests.CatalogAsync(cook);

        using var created = await cook.Client.PostAsJsonAsync(
            "/api/cook/menus", MenuSetsTests.Body(Tomorrow, "sets", MenuSetsTests.S(theirs.SetA, 40_000)), CookApi.Json, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, created.StatusCode);

        var menu = await cook.PostAsync<MenuResponse>("/api/cook/menus", MenuSetsTests.Body(Tomorrow, "mixed", MenuSetsTests.S(mine.SetA, 40_000), MenuSetsTests.D(mine.Salad, 8_000)));
        using var put = await cook.Client.PutAsJsonAsync(
            $"/api/cook/menus/{menu.Id}", MenuSetsTests.Body(Tomorrow, "mixed", MenuSetsTests.S(theirs.SetB, 42_000), MenuSetsTests.D(mine.Salad, 8_000)), CookApi.Json, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);

        using var add = await cook.Client.PostAsJsonAsync($"/api/cook/menus/{menu.Id}/items", MenuSetsTests.S(theirs.SetB, 42_000), CookApi.Json, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, add.StatusCode);

        var after = await cook.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}");
        Assert.DoesNotContain(after.Items, item => item.SetId == theirs.SetA || item.SetId == theirs.SetB);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        Assert.Equal(0, await db.DailyMenuItems.IgnoreQueryFilters().CountAsync(item => item.CookId == victim.Cook.CookId && item.SetId != null, Ct));
        Assert.Equal(0, await db.DailyMenuSetItems.IgnoreQueryFilters().CountAsync(item => item.CookId == victim.Cook.CookId, Ct));
    }

    /// <summary>A set costs 1 so'm or more on a menu write (SPEC "Set katalogi"); the draft PATCH let 0 through, the PUT and the catalog do not.</summary>
    [Fact]
    public async Task PatchingASetRowPriceToZero_OnADraft_IsRefused()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await MenuSetsTests.CatalogAsync(api);
        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuSetsTests.Body(Tomorrow, "sets", MenuSetsTests.S(c.SetA, 40_000)));
        var row = Assert.Single(menu.Items, item => item.SetId == c.SetA);

        using var zero = await api.Client.PatchAsJsonAsync($"/api/cook/menus/{menu.Id}/items/{row.Id}", new { price = 0 }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
        Assert.Equal(40_000, (await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}")).Items.Single(item => item.Id == row.Id).Price);
    }

    /// <summary>The same set added to a live menu twice at once: one wins, the other is 409 <c>set_on_menu</c>, never a 5xx or a second row.</summary>
    [Fact]
    public async Task ParallelAddOfOneSet_ToALiveMenu_OneRow_NoServerError()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var c = await MenuSetsTests.CatalogAsync(api);
        var menu = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuSetsTests.Body(Tomorrow, "mixed", MenuSetsTests.S(c.SetA, 40_000), MenuSetsTests.D(c.Palov, 35_000, 20)));
        await api.PostAsync<MenuResponse>($"/api/cook/menus/{menu.Id}/publish", new { groupIds = Array.Empty<long>() });
        using var start = new Barrier(5);

        var statuses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(async () =>
        {
            start.SignalAndWait(Ct);
            using var response = await api.Client.PostAsJsonAsync($"/api/cook/menus/{menu.Id}/items", MenuSetsTests.S(c.SetB, 42_000), CookApi.Json, Ct);
            return response.StatusCode;
        })));

        Assert.Equal(1, statuses.Count(status => status == HttpStatusCode.OK));
        Assert.DoesNotContain(statuses, status => (int)status >= 500);
        var after = await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}");
        Assert.Single(after.Items, item => item.SetId == c.SetB);
        Assert.Single(after.Items, item => item.DishId == c.Salad);
    }
}
