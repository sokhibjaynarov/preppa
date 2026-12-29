using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Preppa.Api.Auth;
using Preppa.Api.Store;
using Preppa.Api.Tests.Customers;

namespace Preppa.Api.Tests.Store;

/// <summary>Criteria 27 and 28: many people on one site ask the database little and never take the API's connections.</summary>
public sealed class StoreCacheTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ManyAtOnce_AskOnce_AndTheAnswerIsKept()
    {
        using var cache = NewCache(TimeSpan.FromMinutes(1));
        var asked = 0;
        var answer = new TaskCompletionSource<string>();

        var requests = Enumerable.Range(0, 200).Select(_ => cache.GetAsync("a", (_, _) => { Interlocked.Increment(ref asked); return answer.Task; }, Ct)).ToList();
        answer.SetResult("menu");
        var answers = await Task.WhenAll(requests);
        var later = await cache.GetAsync("a", (_, _) => Task.FromResult("another"), Ct);

        Assert.Equal(1, asked);
        Assert.All(answers, text => Assert.Equal("menu", text));
        Assert.Equal("menu", later);
    }

    [Fact]
    public async Task DifferentQuestions_NeverHoldMoreThanTheirConnections()
    {
        using var cache = NewCache(TimeSpan.Zero);
        var running = 0;
        var most = 0;

        await Task.WhenAll(Enumerable.Range(0, 60).Select(number => cache.GetAsync($"q{number}", async (_, token) =>
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref most, now);
            await Task.Delay(5, token);
            Interlocked.Decrement(ref running);
            return number;
        }, Ct)));

        Assert.Equal(StoreCache.Connections, most);
    }

    [Fact]
    public async Task AVisitorWhoLeaves_DoesNotStopTheOthers_AndAFailureIsNotKept()
    {
        using var cache = NewCache(TimeSpan.FromMinutes(1));
        using var leaves = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var answer = new TaskCompletionSource<int>();
        var first = cache.GetAsync("a", (_, _) => answer.Task, leaves.Token);
        var second = cache.GetAsync("a", (_, _) => answer.Task, Ct);

        await leaves.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        answer.SetException(new InvalidOperationException("database"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => second);

        Assert.Equal(7, await cache.GetAsync("a", (_, _) => Task.FromResult(7), Ct));
    }

    /// <summary>On the wire: the second visitor gets the first one's answer although the dish has changed since.</summary>
    [Fact]
    public async Task Site_GivesTheKeptAnswer()
    {
        var world = await CustomerApi.SeedWorldAsync(fixture.Services);
        var slug = await StoreApi.OpenAsync(fixture.Services, world.Cook.CookId);
        await using var factory = new ApiFactory(fixture.ConnectionString, new Dictionary<string, string?> { ["Store:CacheFor"] = "00:01:00" });
        using var visitor = factory.CreateClient();

        var first = await StoreApi.GetAsync(visitor, slug, "/dishes");
        await StoreApi.WriteAsync(fixture.Services, db => db.Dishes.IgnoreQueryFilters().Where(dish => dish.Id == world.PlovDishId)
            .ExecuteUpdateAsync(set => set.SetProperty(dish => dish.Name, "Yangi nom"), Ct));
        var second = await StoreApi.GetAsync(visitor, slug, "/dishes");

        Assert.Contains("Plov", first.Body, StringComparison.Ordinal);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task OneAddress_IsLimited()
    {
        await using var factory = new ApiFactory(fixture.ConnectionString, new Dictionary<string, string?> { [$"{AddressLimitOptions.SectionName}:Store"] = "3" });
        using var visitor = factory.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            statuses.Add((await StoreApi.GetAsync(visitor, "nobody-has-this")).Status);
        }

        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests], statuses);
    }

    private StoreCache NewCache(TimeSpan keep) =>
        new(fixture.Services.GetRequiredService<IServiceScopeFactory>(), Options.Create(new StoreOptions { CacheFor = keep }));

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while ((seen = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, seen) != seen)
        {
        }
    }
}
