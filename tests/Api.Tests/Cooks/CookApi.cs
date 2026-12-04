using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Tests.Seed;
using SkiaSharp;

namespace Oshpazim.Api.Tests.Cooks;

/// <summary>A seeded cook and an HTTP client carrying that cook's Mini App token.</summary>
internal sealed class CookApi : IDisposable
{
    private CookApi(SeededCook cook, HttpClient client)
    {
        Cook = cook;
        Client = client;
    }

    public SeededCook Cook { get; }

    public HttpClient Client { get; }

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The API's own JSON options (snake_case enum values).</summary>
    public static JsonSerializerOptions Json { get; private set; } = JsonSerializerOptions.Web;

    public static async Task<CookApi> CreateAsync(ApiPostgresFixture fixture)
    {
        Json = fixture.Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var token = fixture.Services.GetRequiredService<JwtIssuer>()
            .IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, [Roles.Customer, Roles.Cook]).Token;
        return new CookApi(cook, fixture.CreateClient(token));
    }

    public async Task<T> PostAsync<T>(string path, object body)
    {
        using var response = await Client.PostAsJsonAsync(path, body, Json, Ct);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>(Json, Ct))!;
    }

    public async Task<T> PutAsync<T>(string path, object body)
    {
        using var response = await Client.PutAsJsonAsync(path, body, Json, Ct);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>(Json, Ct))!;
    }

    public async Task<T> PatchAsync<T>(string path, object body)
    {
        using var response = await Client.PatchAsJsonAsync(path, body, Json, Ct);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>(Json, Ct))!;
    }

    public async Task<T> GetAsync<T>(string path)
    {
        using var response = await Client.GetAsync(path, Ct);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>(Json, Ct))!;
    }

    public Task<HttpResponseMessage> UploadAsync(string path, byte[] content, string contentType = "image/jpeg")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", "photo.jpg");
        return Client.PutAsync(path, form, Ct);
    }

    public static byte[] Jpeg(int width, int height)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Orange);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 85);
        return data.ToArray();
    }

    public void Dispose() => Client.Dispose();

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"{(int)response.StatusCode} {response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        }
    }
}
