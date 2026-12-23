using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Cooks;
using Preppa.Domain.Cooks;
using Preppa.Domain.Users;

namespace Preppa.Api.Tests.Cooks;

public sealed class GroupSettingsTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    [Fact]
    public async Task Update_SetsLanguageAndLinkedAddresses()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await new MenuEndpointsTests(fixture).SeedGroupAsync(api);
        var itPark = await api.PostAsync<AddressResponse>("/api/cook/addresses", new { name = "IT Park", lat = 41.3111, lng = 69.2797 });
        var bank = await api.PostAsync<AddressResponse>("/api/cook/addresses", new { name = "Bank", lat = 41.3111, lng = 69.2797 });

        var updated = await api.PutAsync<CookGroupResponse>($"/api/cook/groups/{group}", new { language = "ru", addressIds = new[] { itPark.Id, bank.Id } });
        var english = await api.PutAsync<CookGroupResponse>($"/api/cook/groups/{group}", new { language = "en", addressIds = new[] { itPark.Id } });
        var narrowed = await api.PutAsync<CookGroupResponse>($"/api/cook/groups/{group}", new { language = "uz", addressIds = new[] { bank.Id } });

        Assert.Equal(Language.Ru, updated.Language);
        Assert.Equal(new[] { itPark.Id, bank.Id }.Order(), updated.AddressIds.Order());
        Assert.Equal(Language.En, english.Language); // step 18: a group may get its posts in English
        Assert.Equal(Language.Uz, narrowed.Language);
        Assert.Equal([bank.Id], narrowed.AddressIds);
        var listed = Assert.Single(await api.GetAsync<List<CookGroupResponse>>("/api/cook/groups"));
        Assert.Equal([bank.Id], listed.AddressIds);
    }

    /// <summary>One change of the addresses sent twice at once (a double tap): the second save finds it done and answers the same.</summary>
    [Fact]
    public async Task Update_TwiceAtOnce_BothSucceed()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await new MenuEndpointsTests(fixture).SeedGroupAsync(api);
        var itPark = await api.PostAsync<AddressResponse>("/api/cook/addresses", new { name = "IT Park", lat = 41.3111, lng = 69.2797 });
        var bank = await api.PostAsync<AddressResponse>("/api/cook/addresses", new { name = "Bank", lat = 41.3111, lng = 69.2797 });
        await api.PutAsync<CookGroupResponse>($"/api/cook/groups/{group}", new { language = "uz", addressIds = new[] { itPark.Id } });
        await using var other = await HeldTransaction.BeginAsync(fixture.Services, async db =>
        {
            (await db.TgGroups.IgnoreQueryFilters().SingleAsync(row => row.Id == group, Ct)).Language = Language.Ru;
            db.GroupAddresses.Remove(await db.GroupAddresses.IgnoreQueryFilters().SingleAsync(link => link.GroupId == group, Ct));
            db.GroupAddresses.Add(new GroupAddress { CookId = api.Cook.CookId, GroupId = group, AddressId = bank.Id });
        });

        var save = api.Client.PutAsJsonAsync($"/api/cook/groups/{group}", new { language = "ru", addressIds = new[] { bank.Id } }, CookApi.Json, Ct);
        await other.WaitUntilBlockingAsync(save);
        await other.CommitAsync();
        using var response = await save;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<CookGroupResponse>(CookApi.Json, Ct);
        Assert.Equal(Language.Ru, updated!.Language);
        Assert.Equal([bank.Id], updated.AddressIds);
    }

    [Fact]
    public async Task Update_OtherCooksGroupOrAddress_IsRejected()
    {
        using var a = await CookApi.CreateAsync(fixture);
        using var b = await CookApi.CreateAsync(fixture);
        var groupA = await new MenuEndpointsTests(fixture).SeedGroupAsync(a);
        var groupB = await new MenuEndpointsTests(fixture).SeedGroupAsync(b);
        var addressB = await b.PostAsync<AddressResponse>("/api/cook/addresses", new { name = "B manzil", lat = 41.3111, lng = 69.2797 });

        using var foreignGroup = await a.Client.PutAsJsonAsync($"/api/cook/groups/{groupB}", new { language = "uz", addressIds = Array.Empty<long>() }, CookApi.Json, Ct);
        using var foreignAddress = await a.Client.PutAsJsonAsync($"/api/cook/groups/{groupA}", new { language = "uz", addressIds = new[] { addressB.Id } }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.NotFound, foreignGroup.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, foreignAddress.StatusCode);
    }

    /// <summary>Only shared addresses are linked to groups: a personal id is as unknown as another cook's.</summary>
    [Fact]
    public async Task Update_PersonalAddress_IsRejected()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await new MenuEndpointsTests(fixture).SeedGroupAsync(api);
        var customer = await api.PostAsync<CookCustomerResponse>("/api/cook/customers", new { name = "Malika", phone = "90 555 22 11" });
        var home = await api.PostAsync<Preppa.Api.Addresses.PersonalAddressResponse>(
            $"/api/cook/customers/{customer.Id}/addresses", new { name = "Uy", addressText = "Chilonzor" });

        using var response = await api.Client.PutAsJsonAsync($"/api/cook/groups/{group}", new { language = "uz", addressIds = new[] { home.Id } }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(Assert.Single(await api.GetAsync<List<CookGroupResponse>>("/api/cook/groups")).AddressIds);
    }
}
