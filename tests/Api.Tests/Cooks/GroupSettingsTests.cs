using System.Net;
using System.Net.Http.Json;
using Oshpazim.Api.Cooks;
using Oshpazim.Domain.Users;

namespace Oshpazim.Api.Tests.Cooks;

public sealed class GroupSettingsTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    [Fact]
    public async Task Update_SetsLanguageAndLinkedOffices()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await new MenuEndpointsTests(fixture).SeedGroupAsync(api);
        var itPark = await api.PostAsync<OfficeResponse>("/api/cook/offices", new { name = "IT Park", deliveryFee = 5_000 });
        var bank = await api.PostAsync<OfficeResponse>("/api/cook/offices", new { name = "Bank", deliveryFee = 5_000 });

        var updated = await api.PutAsync<CookGroupResponse>($"/api/cook/groups/{group}", new { language = "ru", officeIds = new[] { itPark.Id, bank.Id } });
        var narrowed = await api.PutAsync<CookGroupResponse>($"/api/cook/groups/{group}", new { language = "uz", officeIds = new[] { bank.Id } });

        Assert.Equal(Language.Ru, updated.Language);
        Assert.Equal(new[] { itPark.Id, bank.Id }.Order(), updated.OfficeIds.Order());
        Assert.Equal(Language.Uz, narrowed.Language);
        Assert.Equal([bank.Id], narrowed.OfficeIds);
        var listed = Assert.Single(await api.GetAsync<List<CookGroupResponse>>("/api/cook/groups"));
        Assert.Equal([bank.Id], listed.OfficeIds);
    }

    [Fact]
    public async Task Update_OtherCooksGroupOrOffice_IsRejected()
    {
        using var a = await CookApi.CreateAsync(fixture);
        using var b = await CookApi.CreateAsync(fixture);
        var groupA = await new MenuEndpointsTests(fixture).SeedGroupAsync(a);
        var groupB = await new MenuEndpointsTests(fixture).SeedGroupAsync(b);
        var officeB = await b.PostAsync<OfficeResponse>("/api/cook/offices", new { name = "B ofis", deliveryFee = 0 });

        using var foreignGroup = await a.Client.PutAsJsonAsync($"/api/cook/groups/{groupB}", new { language = "uz", officeIds = Array.Empty<long>() }, CookApi.Json, Ct);
        using var foreignOffice = await a.Client.PutAsJsonAsync($"/api/cook/groups/{groupA}", new { language = "uz", officeIds = new[] { officeB.Id } }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.NotFound, foreignGroup.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, foreignOffice.StatusCode);
    }
}
