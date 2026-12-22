using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Tests.Cooks;

/// <summary>
/// SPEC "Menyu e'loni": <c>POST /api/cook/menus/{id}/groups</c> sends a published menu to more groups. There is one post per
/// menu and group, so a repeat adds nothing; a menu that takes no orders gets no new post.
/// </summary>
public sealed class MenuGroupsTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    private static DateOnly Tomorrow => TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(1);

    [Fact]
    public async Task OpenMenu_EachNewGroupGetsOnePost_AGroupThatHasOneIsSkipped()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (first, second, third) = (await GroupAsync(api), await GroupAsync(api), await GroupAsync(api));
        var menu = await PublishAsync(api, [first]);
        var before = Assert.Single(await PostsAsync(menu.Id));

        var added = await api.PostAsync<MenuResponse>($"/api/cook/menus/{menu.Id}/groups", new { groupIds = new[] { first, second } });

        Assert.Equal((MenuStatus.Open, menu.PublishAt), (added.Status, added.PublishAt));
        Assert.Equal([first, second], added.Posts.Select(post => post.GroupId).Order());
        var rows = await PostsAsync(menu.Id);
        Assert.Equal([(before.Id, first), (rows[1].Id, second)], rows.Select(row => (row.Id, row.GroupId))); // the first post is the same row
        Assert.All(rows, row => Assert.Equal(api.Cook.CookId, row.CookId));

        // The same request again (a lost answer), and one id twice.
        await api.PostAsync<MenuResponse>($"/api/cook/menus/{menu.Id}/groups", new { groupIds = new[] { first, second } });
        Assert.Equal(rows.Select(row => row.Id), (await PostsAsync(menu.Id)).Select(row => row.Id));
        await api.PostAsync<MenuResponse>($"/api/cook/menus/{menu.Id}/groups", new { groupIds = new[] { third, third } });
        Assert.Equal([first, second, third], (await PostsAsync(menu.Id)).Select(row => row.GroupId));
    }

    [Fact]
    public async Task ScheduledMenu_TheNewGroupsPostWaitsForTheOpening()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (first, second) = (await GroupAsync(api), await GroupAsync(api));
        var menu = await PublishAsync(api, [first], publishAt: TashkentTime.At(Tomorrow, new TimeOnly(8, 0)));

        var added = await api.PostAsync<MenuResponse>($"/api/cook/menus/{menu.Id}/groups", new { groupIds = new[] { second } });

        Assert.Equal((MenuStatus.Scheduled, menu.PublishAt), (added.Status, added.PublishAt));
        Assert.Equal([(first, MenuPostStatus.Pending), (second, MenuPostStatus.Pending)], added.Posts.OrderBy(post => post.GroupId).Select(post => (post.GroupId, post.Status)));
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("closed")]
    [InlineData("cancelled")]
    [InlineData("deadline passed")]
    public async Task MenuThatTakesNoOrders_Returns409MenuClosed(string state)
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        var menu = state == "draft" ? await MenuEndpointsTests.DraftAsync(api) : await PublishAsync(api, []);
        await WithDbAsync(db => db.DailyMenus.IgnoreQueryFilters().Where(row => row.Id == menu.Id).ExecuteUpdateAsync(
            set => _ = state switch
            {
                "closed" => set.SetProperty(row => row.Status, MenuStatus.Closed),
                "cancelled" => set.SetProperty(row => row.Status, MenuStatus.Cancelled),
                "deadline passed" => set.SetProperty(row => row.DeadlineAt, DateTimeOffset.UtcNow.AddSeconds(-1)),
                _ => set.SetProperty(row => row.Status, MenuStatus.Draft),
            },
            Ct));

        Assert.Equal((HttpStatusCode.Conflict, "menu_closed"), await RefusalAsync(api, menu.Id, new { groupIds = new[] { group } }));
        Assert.Empty(await PostsAsync(menu.Id));
    }

    [Fact]
    public async Task GroupsTheMenuCannotGoTo_Return400_AndNoneOfTheOthersGetsAPost()
    {
        using var api = await CookApi.CreateAsync(fixture);
        using var stranger = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        var left = await GroupAsync(api, GroupBotStatus.Left);
        var foreign = await GroupAsync(stranger);
        var menu = await PublishAsync(api, []);

        object[] bodies =
        [
            new { groupIds = new[] { group, left } }, new { groupIds = new[] { group, foreign } }, new { groupIds = new[] { group, long.MaxValue } },
            new { groupIds = Array.Empty<long>() }, new { groupIds = (long[]?)null }, new { },
        ];
        foreach (var body in bodies)
        {
            Assert.Equal((HttpStatusCode.BadRequest, "invalid_groups"), await RefusalAsync(api, menu.Id, body));
        }

        Assert.Empty(await PostsAsync(menu.Id));
        using var response = await stranger.Client.PostAsJsonAsync($"/api/cook/menus/{menu.Id}/groups", new { groupIds = new[] { foreign } }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ParallelRequests_OnePostPerGroup_AndEveryAnswerIsOk()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (first, second) = (await GroupAsync(api), await GroupAsync(api));
        var menu = await PublishAsync(api, []);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            api.Client.PostAsJsonAsync($"/api/cook/menus/{menu.Id}/groups", new { groupIds = new[] { second, first } }, Ct)));

        Assert.All(responses, response =>
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
        });
        Assert.Equal([first, second], (await PostsAsync(menu.Id)).Select(row => row.GroupId).Order());
    }

    /// <summary>
    /// The owner blocks the cook at the same moment: the block holds the cook row and is about to drop the scheduled menu's
    /// posts and send it back to draft. The request waits for it, as a publish does, so no new post is left on that draft.
    /// </summary>
    [Fact]
    public async Task CookBlockedMeanwhile_Returns409CookSuspended_AndWritesNoPost()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (first, second) = (await GroupAsync(api), await GroupAsync(api));
        var menu = await PublishAsync(api, [first], publishAt: TashkentTime.At(Tomorrow, new TimeOnly(8, 0)));
        await using var block = await HeldTransaction.BeginAsync(fixture.Services, async db =>
        {
            (await db.Cooks.IgnoreQueryFilters().SingleAsync(cook => cook.Id == api.Cook.CookId, Ct)).Status = CookStatus.Suspended;
            await db.SaveChangesAsync(Ct);
        });

        var request = api.Client.PostAsJsonAsync($"/api/cook/menus/{menu.Id}/groups", new { groupIds = new[] { second } }, Ct);
        await block.WaitUntilBlockingAsync(request);
        await block.CommitAsync();
        using var response = await request;

        Assert.Equal((HttpStatusCode.Conflict, "cook_suspended"), (response.StatusCode, await DishEndpointsTests.CodeAsync(response)));
        Assert.Equal([first], (await PostsAsync(menu.Id)).Select(row => row.GroupId));
    }

    private Task<long> GroupAsync(CookApi api, GroupBotStatus status = GroupBotStatus.Member) =>
        new MenuEndpointsTests(fixture).SeedGroupAsync(api, status);

    private static async Task<MenuResponse> PublishAsync(CookApi api, long[] groupIds, DateTimeOffset? publishAt = null)
    {
        var draft = await MenuEndpointsTests.DraftAsync(api);
        return await api.PostAsync<MenuResponse>($"/api/cook/menus/{draft.Id}/publish", new { groupIds, publishAt });
    }

    private static async Task<(HttpStatusCode Status, string? Code)> RefusalAsync(CookApi api, long menuId, object body)
    {
        using var response = await api.Client.PostAsJsonAsync($"/api/cook/menus/{menuId}/groups", body, Ct);
        return (response.StatusCode, await DishEndpointsTests.CodeAsync(response));
    }

    private Task<List<MenuPost>> PostsAsync(long menuId) => WithDbAsync(db =>
        db.MenuPosts.IgnoreQueryFilters().AsNoTracking().Where(post => post.MenuId == menuId).OrderBy(post => post.Id).ToListAsync(Ct));

    private async Task<T> WithDbAsync<T>(Func<PreppaDbContext, Task<T>> work)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<PreppaDbContext>());
    }
}
