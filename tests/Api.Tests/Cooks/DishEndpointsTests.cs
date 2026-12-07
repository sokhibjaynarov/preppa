using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Menus;
using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Persistence;
using SkiaSharp;

namespace Oshpazim.Api.Tests.Cooks;

public sealed class DishEndpointsTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    private static object Plov(long price = 30_000, int? defaultLimit = 20) => new
    {
        name = "Plov",
        description = "Guruch, sabzi, mol go'shti",
        category = "second_course",
        price,
        defaultLimit,
    };

    [Fact]
    public async Task Create_ThenListAndGet()
    {
        using var api = await CookApi.CreateAsync(fixture);

        var created = await api.PostAsync<DishResponse>("/api/cook/dishes", Plov());

        Assert.Equal("Plov", created.Name);
        Assert.Equal(DishCategory.SecondCourse, created.Category);
        Assert.Equal(30_000, created.Price);
        Assert.Equal(20, created.DefaultLimit);
        Assert.False(created.Archived);
        Assert.Null(created.PhotoUrl);
        var list = await api.GetAsync<List<DishResponse>>("/api/cook/dishes");
        Assert.Equal([created.Id], list.Select(dish => dish.Id));
        Assert.Equal(created, await api.GetAsync<DishResponse>($"/api/cook/dishes/{created.Id}"));
    }

    [Fact]
    public async Task Update_ChangesFields()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var created = await api.PostAsync<DishResponse>("/api/cook/dishes", Plov());

        var updated = await api.PutAsync<DishResponse>($"/api/cook/dishes/{created.Id}", new
        {
            name = "To'y oshi", description = (string?)null, category = "second_course", price = 35_000, defaultLimit = (int?)null,
        });

        Assert.Equal(("To'y oshi", 35_000L, (int?)null, (string?)null), (updated.Name, updated.Price, updated.DefaultLimit, updated.Description));
    }

    [Fact]
    public async Task Archive_HidesFromActiveList_RestoreBringsBack()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var created = await api.PostAsync<DishResponse>("/api/cook/dishes", Plov());

        var archived = await api.PostAsync<DishResponse>($"/api/cook/dishes/{created.Id}/archive", new { });

        Assert.True(archived.Archived);
        Assert.Empty(await api.GetAsync<List<DishResponse>>("/api/cook/dishes"));
        Assert.Single(await api.GetAsync<List<DishResponse>>("/api/cook/dishes?archived=true"));
        var restored = await api.PostAsync<DishResponse>($"/api/cook/dishes/{created.Id}/restore", new { });
        Assert.False(restored.Archived);
    }

    [Fact]
    public async Task Create_OtherCategory_IsSaved()
    {
        using var api = await CookApi.CreateAsync(fixture);

        var created = await api.PostAsync<DishResponse>(
            "/api/cook/dishes", new { name = "Non", category = "other", price = 5_000, defaultLimit = (int?)null });

        Assert.Equal(DishCategory.Other, created.Category);
        Assert.Equal(DishCategory.Other, (await api.GetAsync<DishResponse>($"/api/cook/dishes/{created.Id}")).Category);
    }

    [Fact]
    public async Task Create_UnknownCategory_Returns400()
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var response = await api.Client.PostAsJsonAsync(
            "/api/cook/dishes", new { name = "Non", category = "bread", price = 5_000 }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("", 30_000, 20)]
    [InlineData("Plov", -1, 20)]
    [InlineData("Plov", 30_000, 0)]
    public async Task Create_InvalidFields_Return400(string name, long price, int defaultLimit)
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var response = await api.Client.PostAsJsonAsync(
            "/api/cook/dishes", new { name, category = "salad", price, defaultLimit }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UploadPhoto_Stores800pxWebpAndReturnsR2Url()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var dish = await api.PostAsync<DishResponse>("/api/cook/dishes", Plov());

        using var response = await api.UploadAsync($"/api/cook/dishes/{dish.Id}/photo", CookApi.Jpeg(1600, 1200));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<DishResponse>(CookApi.Json, Ct))!;
        Assert.StartsWith($"{ApiFactory.ImageBaseUrl}/cooks/{api.Cook.CookId}/dishes/", updated.PhotoUrl);
        var stored = fixture.Factory.Images.Objects[KeyOf(updated.PhotoUrl)];
        Assert.Equal("image/webp", stored.ContentType);
        using var codec = SKCodec.Create(new MemoryStream(stored.Content));
        Assert.Equal((800, 600), (codec.Info.Width, codec.Info.Height));
        Assert.Equal(updated.PhotoUrl, (await api.GetAsync<DishResponse>($"/api/cook/dishes/{dish.Id}")).PhotoUrl);
    }

    [Fact]
    public async Task ReplacePhoto_DeletesOldObject()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var dish = await api.PostAsync<DishResponse>("/api/cook/dishes", Plov());
        using var first = await api.UploadAsync($"/api/cook/dishes/{dish.Id}/photo", CookApi.Jpeg(100, 100));
        var oldKey = KeyOf((await first.Content.ReadFromJsonAsync<DishResponse>(CookApi.Json, Ct))!.PhotoUrl);

        using var second = await api.UploadAsync($"/api/cook/dishes/{dish.Id}/photo", CookApi.Jpeg(120, 100));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.False(fixture.Factory.Images.Objects.ContainsKey(oldKey));
        Assert.True(fixture.Factory.Images.Objects.ContainsKey(KeyOf((await second.Content.ReadFromJsonAsync<DishResponse>(CookApi.Json, Ct))!.PhotoUrl)));
    }

    [Fact]
    public async Task DeletePhoto_ClearsKeyAndObject()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var dish = await api.PostAsync<DishResponse>("/api/cook/dishes", Plov());
        using var upload = await api.UploadAsync($"/api/cook/dishes/{dish.Id}/photo", CookApi.Jpeg(100, 100));
        var key = KeyOf((await upload.Content.ReadFromJsonAsync<DishResponse>(CookApi.Json, Ct))!.PhotoUrl);

        using var response = await api.Client.DeleteAsync($"/api/cook/dishes/{dish.Id}/photo", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null((await response.Content.ReadFromJsonAsync<DishResponse>(CookApi.Json, Ct))!.PhotoUrl);
        Assert.False(fixture.Factory.Images.Objects.ContainsKey(key));
    }

    [Fact]
    public async Task UploadPhoto_NotAnImage_Returns400WithCode()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var dish = await api.PostAsync<DishResponse>("/api/cook/dishes", Plov());

        using var response = await api.UploadAsync($"/api/cook/dishes/{dish.Id}/photo", "not an image"u8.ToArray(), "text/plain");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("not_an_image", await CodeAsync(response));
    }

    [Fact]
    public async Task UploadPhoto_Over10MB_Returns400WithCode()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var dish = await api.PostAsync<DishResponse>("/api/cook/dishes", Plov());

        using var response = await api.UploadAsync($"/api/cook/dishes/{dish.Id}/photo", new byte[ImageProcessor.MaxBytes + 1]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("too_large", await CodeAsync(response));
    }

    [Fact]
    public async Task UploadPhoto_WithoutFile_Returns400()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var dish = await api.PostAsync<DishResponse>("/api/cook/dishes", Plov());

        using var response = await api.Client.PutAsync(
            $"/api/cook/dishes/{dish.Id}/photo", new MultipartFormDataContent { { new StringContent("x"), "other" } }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UploadPhoto_StorageNotConfigured_Returns503()
    {
        await using var factory = new ApiFactory(fixture.ConnectionString, configure: builder => builder.ConfigureTestServices(
            services =>
            {
                services.RemoveAll<IImageStore>();
                services.AddSingleton<IImageStore, ThrowingStore>();
            }));
        var cook = await ApiSeed.SeedCookAsync(factory.Services);
        var token = factory.Services.GetRequiredService<JwtIssuer>()
            .IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, [Roles.Cook]).Token;
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        using var created = await client.PostAsJsonAsync("/api/cook/dishes", Plov(), Ct);
        var dish = (await created.Content.ReadFromJsonAsync<DishResponse>(CookApi.Json, Ct))!;
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        await db.Dishes.IgnoreQueryFilters().Where(row => row.Id == dish.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.PhotoKey, "old/key.webp"), Ct);
        var form = new MultipartFormDataContent { { new ByteArrayContent(CookApi.Jpeg(100, 100)), "file", "a.jpg" } };

        using var response = await client.PutAsync($"/api/cook/dishes/{dish.Id}/photo", form, Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("images_unavailable", await CodeAsync(response));
        var photoKey = await db.Dishes.IgnoreQueryFilters().AsNoTracking()
            .Where(row => row.Id == dish.Id).Select(row => row.PhotoKey).SingleAsync(Ct);
        Assert.Equal("old/key.webp", photoKey);
    }

    /// <summary>
    /// A configured R2 that fails (<c>ImageStoreUnavailableException</c> with its cause), not only a missing one: 503
    /// <c>images_unavailable</c>, and the dish keeps the photo it had.
    /// </summary>
    [Fact]
    public async Task UploadPhoto_StorageFails_Returns503_AndKeepsThePhoto()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var dish = await api.PostAsync<DishResponse>("/api/cook/dishes", Plov());
        using (var first = await api.UploadAsync($"/api/cook/dishes/{dish.Id}/photo", CookApi.Jpeg(400, 300)))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        var before = await api.GetAsync<DishResponse>($"/api/cook/dishes/{dish.Id}");
        var prefix = $"cooks/{api.Cook.CookId}/dishes/";
        fixture.Factory.Images.FailWritesUnder(prefix, new ImageStoreUnavailableException(new HttpRequestException()));
        try
        {
            using var response = await api.UploadAsync($"/api/cook/dishes/{dish.Id}/photo", CookApi.Jpeg(100, 100));

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("images_unavailable", await CodeAsync(response));
        }
        finally
        {
            fixture.Factory.Images.ClearWriteFaults(prefix);
        }

        Assert.NotNull(before.PhotoUrl);
        Assert.Equal(before.PhotoUrl, (await api.GetAsync<DishResponse>($"/api/cook/dishes/{dish.Id}")).PhotoUrl);
        Assert.True(fixture.Factory.Images.Objects.ContainsKey(KeyOf(before.PhotoUrl)));
    }

    [Fact]
    public async Task OtherCooksDish_Returns404Everywhere()
    {
        using var a = await CookApi.CreateAsync(fixture);
        using var b = await CookApi.CreateAsync(fixture);
        var dishB = await b.PostAsync<DishResponse>("/api/cook/dishes", Plov());

        HttpResponseMessage[] responses =
        [
            await a.Client.GetAsync($"/api/cook/dishes/{dishB.Id}", Ct),
            await a.Client.PutAsJsonAsync($"/api/cook/dishes/{dishB.Id}", Plov(price: 1), Ct),
            await a.Client.PostAsJsonAsync($"/api/cook/dishes/{dishB.Id}/archive", new { }, Ct),
            await a.Client.PostAsJsonAsync($"/api/cook/dishes/{dishB.Id}/restore", new { }, Ct),
            await a.UploadAsync($"/api/cook/dishes/{dishB.Id}/photo", CookApi.Jpeg(100, 100)),
            await a.Client.DeleteAsync($"/api/cook/dishes/{dishB.Id}/photo", Ct),
        ];

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        Assert.DoesNotContain(dishB.Id, (await a.GetAsync<List<DishResponse>>("/api/cook/dishes?archived=true")).Select(d => d.Id));
        var untouched = await b.GetAsync<DishResponse>($"/api/cook/dishes/{dishB.Id}");
        Assert.Equal((30_000L, false, (string?)null), (untouched.Price, untouched.Archived, untouched.PhotoUrl));
    }

    internal static string KeyOf(string? url) => url![(ApiFactory.ImageBaseUrl.Length + 1)..];

    internal static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private sealed class ThrowingStore : IImageStore
    {
        public Task PutAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken) =>
            throw new ImageStoreUnavailableException();

        public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken) => throw new ImageStoreUnavailableException();

        public Task DeleteAsync(string key, CancellationToken cancellationToken) => throw new ImageStoreUnavailableException();
    }
}
