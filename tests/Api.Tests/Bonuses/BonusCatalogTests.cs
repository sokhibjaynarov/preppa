using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Preppa.Api.Tests.Cooks;
using SkiaSharp;
using static Preppa.Api.Tests.Bonuses.BonusTestKit;

namespace Preppa.Api.Tests.Bonuses;

/// <summary>
/// The bonus catalog (SPEC "Har bir taomga bonus" §1.4–1.6, items 1–5): name rules, unique names, the 30 limit,
/// archive/restore, the optional photo (exactly like dish photos) and tenant isolation.
/// </summary>
public sealed class BonusCatalogTests(ApiPostgresFixture fixture)
{
    private static string KeyOf(string? url) => url![(ApiFactory.ImageBaseUrl.Length + 1)..];

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))?["code"]?.GetValue<string>();

    [Fact]
    public async Task Create_TrimsAndCollapsesSpaces_ListInCreatedOrder_GetOne()
    {
        using var api = await CookApi.CreateAsync(fixture);

        var bread = await CreateAsync(api, "  Non  ");
        var salad = await CreateAsync(api, "Achchiq   salat");

        Assert.Equal(("Non", false, (string?)null), (bread.Name, bread.Archived, bread.PhotoUrl));
        Assert.Equal("Achchiq salat", salad.Name);
        var list = await api.GetAsync<List<BonusDto>>("/api/cook/bonuses");
        Assert.Equal(["Non", "Achchiq salat"], list.Select(bonus => bonus.Name));
        Assert.Equal("Non", (await api.GetAsync<BonusDto>($"/api/cook/bonuses/{bread.Id}")).Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1234567890123456789012345678901")]
    public async Task Create_NameOutOfRange_400OnName(string name)
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var response = await api.Client.PostAsJsonAsync("/api/cook/bonuses", new { name }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))?["errors"]?["name"]);
    }

    [Fact]
    public async Task Create_SameNameIgnoringCase_409_ArchivedOne_409ArchivedExists()
    {
        using var api = await CookApi.CreateAsync(fixture);
        await CreateAsync(api, "Non");
        var coffee = await CreateAsync(api, "Qahva");
        await api.PostAsync<BonusDto>($"/api/cook/bonuses/{coffee.Id}/archive", new { });

        using var same = await api.Client.PostAsJsonAsync("/api/cook/bonuses", new { name = "NON" }, Ct);
        using var archived = await api.Client.PostAsJsonAsync("/api/cook/bonuses", new { name = "qahva" }, Ct);

        Assert.Equal((HttpStatusCode.Conflict, "bonus_exists"), (same.StatusCode, await CodeAsync(same)));
        Assert.Equal((HttpStatusCode.Conflict, "bonus_archived_exists"), (archived.StatusCode, await CodeAsync(archived)));
    }

    [Fact]
    public async Task Create_Over30_409Limit_ArchivedCount()
    {
        using var api = await CookApi.CreateAsync(fixture);
        for (var i = 0; i < 30; i++)
        {
            var bonus = await CreateAsync(api, $"Bonus {i}");
            if (i == 0)
            {
                await api.PostAsync<BonusDto>($"/api/cook/bonuses/{bonus.Id}/archive", new { });
            }
        }

        using var response = await api.Client.PostAsJsonAsync("/api/cook/bonuses", new { name = "Ortiqcha" }, Ct);

        Assert.Equal((HttpStatusCode.Conflict, "bonus_limit"), (response.StatusCode, await CodeAsync(response)));
    }

    [Fact]
    public async Task Rename_SameChecks_AndOwnNameInOtherCaseIsFine()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var bread = await CreateAsync(api, "Non");
        await CreateAsync(api, "Salat");

        var renamed = await api.PutAsync<BonusDto>($"/api/cook/bonuses/{bread.Id}", new { name = " Issiq   non " });
        var recased = await api.PutAsync<BonusDto>($"/api/cook/bonuses/{bread.Id}", new { name = "Issiq Non" });
        using var taken = await api.Client.PutAsJsonAsync($"/api/cook/bonuses/{bread.Id}", new { name = "salat" }, Ct);
        using var empty = await api.Client.PutAsJsonAsync($"/api/cook/bonuses/{bread.Id}", new { name = "" }, Ct);

        Assert.Equal("Issiq non", renamed.Name);
        Assert.Equal("Issiq Non", recased.Name);
        Assert.Equal((HttpStatusCode.Conflict, "bonus_exists"), (taken.StatusCode, await CodeAsync(taken)));
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    [Fact]
    public async Task ArchiveAndRestore_ListFilter()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var bread = await CreateAsync(api, "Non");
        await CreateAsync(api, "Salat");

        var archived = await api.PostAsync<BonusDto>($"/api/cook/bonuses/{bread.Id}/archive", new { });

        Assert.True(archived.Archived);
        Assert.Equal(["Salat"], (await api.GetAsync<List<BonusDto>>("/api/cook/bonuses")).Select(bonus => bonus.Name));
        Assert.Equal(["Non"], (await api.GetAsync<List<BonusDto>>("/api/cook/bonuses?archived=true")).Select(bonus => bonus.Name));

        var restored = await api.PostAsync<BonusDto>($"/api/cook/bonuses/{bread.Id}/restore", new { });

        Assert.False(restored.Archived);
        Assert.Equal(["Non", "Salat"], (await api.GetAsync<List<BonusDto>>("/api/cook/bonuses")).Select(bonus => bonus.Name));
    }

    [Fact]
    public async Task AnotherCooksBonus_404Everywhere_NotListed()
    {
        using var a = await CookApi.CreateAsync(fixture);
        using var b = await CookApi.CreateAsync(fixture);
        var bread = await CreateAsync(a, "Non");

        using var get = await b.Client.GetAsync($"/api/cook/bonuses/{bread.Id}", Ct);
        using var put = await b.Client.PutAsJsonAsync($"/api/cook/bonuses/{bread.Id}", new { name = "X" }, Ct);
        using var archive = await b.Client.PostAsJsonAsync($"/api/cook/bonuses/{bread.Id}/archive", new { }, Ct);
        using var photo = await b.UploadAsync($"/api/cook/bonuses/{bread.Id}/photo", CookApi.Jpeg(100, 100));
        using var deletePhoto = await b.Client.DeleteAsync($"/api/cook/bonuses/{bread.Id}/photo", Ct);

        Assert.All([get, put, archive, photo, deletePhoto], response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        Assert.Empty(await b.GetAsync<List<BonusDto>>("/api/cook/bonuses"));
        Assert.Equal("Non", (await a.GetAsync<BonusDto>($"/api/cook/bonuses/{bread.Id}")).Name);
    }

    // ---- The optional photo: the dish photo path ----

    [Fact]
    public async Task UploadPhoto_Stores800pxWebpUnderBonuses_ReplaceDeletesOld_DeleteClears()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var coffee = await CreateAsync(api, "Qahva");

        using var first = await api.UploadAsync($"/api/cook/bonuses/{coffee.Id}/photo", CookApi.Jpeg(1600, 1200));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var uploaded = (await first.Content.ReadFromJsonAsync<BonusDto>(CookApi.Json, Ct))!;
        Assert.StartsWith($"{ApiFactory.ImageBaseUrl}/cooks/{api.Cook.CookId}/bonuses/", uploaded.PhotoUrl);
        var stored = fixture.Factory.Images.Objects[KeyOf(uploaded.PhotoUrl)];
        Assert.Equal("image/webp", stored.ContentType);
        using (var codec = SKCodec.Create(new MemoryStream(stored.Content)))
        {
            Assert.Equal((800, 600), (codec.Info.Width, codec.Info.Height));
        }

        Assert.Equal(uploaded.PhotoUrl, (await api.GetAsync<List<BonusDto>>("/api/cook/bonuses")).Single().PhotoUrl);

        using var second = await api.UploadAsync($"/api/cook/bonuses/{coffee.Id}/photo", CookApi.Jpeg(120, 100));
        var replaced = (await second.Content.ReadFromJsonAsync<BonusDto>(CookApi.Json, Ct))!;
        Assert.False(fixture.Factory.Images.Objects.ContainsKey(KeyOf(uploaded.PhotoUrl)));
        Assert.True(fixture.Factory.Images.Objects.ContainsKey(KeyOf(replaced.PhotoUrl)));

        using var deleted = await api.Client.DeleteAsync($"/api/cook/bonuses/{coffee.Id}/photo", Ct);
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        Assert.Null((await deleted.Content.ReadFromJsonAsync<BonusDto>(CookApi.Json, Ct))!.PhotoUrl);
        Assert.False(fixture.Factory.Images.Objects.ContainsKey(KeyOf(replaced.PhotoUrl)));
    }

    [Fact]
    public async Task UploadPhoto_NoFile400FileRequired_NotAnImage400()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var coffee = await CreateAsync(api, "Qahva");

        using var noFile = await api.Client.PutAsync(
            $"/api/cook/bonuses/{coffee.Id}/photo", new MultipartFormDataContent { { new StringContent("x"), "other" } }, Ct);
        using var text = await api.UploadAsync($"/api/cook/bonuses/{coffee.Id}/photo", "not an image"u8.ToArray(), "text/plain");

        Assert.Equal((HttpStatusCode.BadRequest, "file_required"), (noFile.StatusCode, await CodeAsync(noFile)));
        Assert.Equal((HttpStatusCode.BadRequest, "not_an_image"), (text.StatusCode, await CodeAsync(text)));
        Assert.Null((await api.GetAsync<BonusDto>($"/api/cook/bonuses/{coffee.Id}")).PhotoUrl);
    }
}
