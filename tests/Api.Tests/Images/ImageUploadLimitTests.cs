using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Tests.Cooks;

namespace Preppa.Api.Tests.Images;

/// <summary>SPEC "Boshqa qoidalar": a photo costs the server memory and processor time, so one user sends 30 a minute at most.</summary>
public sealed class ImageUploadLimitTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static byte[] NotAPhoto => "not an image"u8.ToArray();

    [Fact]
    public async Task The31stUploadInAMinute_Gets429_OnEveryPhotoRoute_OtherUsersAreNotAffected()
    {
        using var api = await CookApi.CreateAsync(fixture);
        using var neighbour = await CookApi.CreateAsync(fixture);
        var dish = await api.PostAsync<DishResponse>("/api/cook/dishes", new { name = "Plov", category = "second_course", price = 30_000 });

        for (var i = 0; i < 30; i++)
        {
            using var allowed = await api.UploadAsync($"/api/cook/dishes/{dish.Id}/photo", NotAPhoto, "text/plain");
            Assert.Equal(HttpStatusCode.BadRequest, allowed.StatusCode);
        }

        using var refused = await api.UploadAsync($"/api/cook/dishes/{dish.Id}/photo", NotAPhoto, "text/plain");
        using var refusedElsewhere = await api.UploadAsync("/api/cook/photo", NotAPhoto, "text/plain");
        using var neighbourUpload = await neighbour.UploadAsync("/api/cook/photo", NotAPhoto, "text/plain");

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("too_many_requests", JsonNode.Parse(await refused.Content.ReadAsStringAsync(Ct))!["code"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.TooManyRequests, refusedElsewhere.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, neighbourUpload.StatusCode);
        // Everything but the uploads stays open.
        Assert.Equal(dish.Id, (await api.GetAsync<DishResponse>($"/api/cook/dishes/{dish.Id}")).Id);
    }

    /// <summary>A new upload route gets its limit by <c>AsPhotoUpload()</c>; receipts have a smaller one of their own.</summary>
    [Fact]
    public void EveryRouteThatTakesAFile_HasAnUploadLimitPerUser()
    {
        var policies = fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetOrderedMetadata<IAcceptsMetadata>().Any(accepts => accepts.ContentTypes.Contains("multipart/form-data")))
            .ToDictionary(
                endpoint => $"{endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Single()} {endpoint.RoutePattern.RawText}",
                endpoint => endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName,
                StringComparer.Ordinal);

        Assert.True(policies.Count >= 6, string.Join(", ", policies.Keys));
        Assert.All(policies, route => Assert.Equal(
            route.Key.EndsWith("/receipts", StringComparison.Ordinal) ? RateLimits.Receipts : RateLimits.ImageUploads, route.Value));
    }
}
