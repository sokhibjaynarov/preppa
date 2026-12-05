using System.Net;
using Oshpazim.Domain.Delivery;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Courier;

/// <summary>
/// Step 13: the courier routes are anonymous, so the limits go by the link: 60 requests a minute per token, and the
/// tokens that open nothing share one bucket of 30 a minute (guessing is slowed down, an active link is not).
/// A host of its own with small limits, so the shared host's tests never meet them.
/// </summary>
public sealed class CourierRateLimitTests(ApiPostgresFixture fixture)
{
    [Fact]
    public async Task PerLink_AndUnknownTokens_HaveTheirOwnLimits()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (_, token) = await world.LinkAsync(fixture.Services, world.ItParkId);
        await using var factory = new ApiFactory(fixture.ConnectionString, new Dictionary<string, string?>
        {
            ["Courier:PermitsPerMinute"] = "4",
            ["Courier:UnknownTokenPermitsPerMinute"] = "2",
        });

        HttpClient Client(string value)
        {
            var client = factory.CreateClient();
            client.DefaultRequestHeaders.Add("X-Courier-Token", value);
            return client;
        }

        using var unknown = Client(CourierLinkRules.NewToken());
        using var another = Client(CourierLinkRules.NewToken());
        using var link = Client(token);

        Assert.Equal(HttpStatusCode.NotFound, (await unknown.GetAsync("/api/courier/page", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await another.GetAsync("/api/courier/page", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await unknown.GetAsync("/api/courier/page", Ct)).StatusCode);

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await link.GetAsync("/api/courier/page", Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await link.GetAsync("/api/courier/page", Ct)).StatusCode);
    }
}
