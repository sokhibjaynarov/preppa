using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Addresses;
using Oshpazim.Api.Cooks;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Cooks;

public sealed class AddressEndpointsTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    private static object ItPark(string? contactPhone = "90 123 45 67", string name = "IT Park") => new
    {
        name,
        addressText = "Mirzo Ulug'bek tumani, IT Park",
        lat = 41.3409,
        lng = 69.3346,
        entrance = "2",
        floor = "3",
        apartment = "305",
        landmark = "Oshxona yonida",
        note = "Qo'ng'iroq qiling",
        contactName = "Aziz",
        contactPhone,
    };

    // ---- Addresses ----

    [Fact]
    public async Task Address_CreateListUpdateArchive()
    {
        using var api = await CookApi.CreateAsync(fixture);

        var created = await api.PostAsync<AddressResponse>("/api/cook/addresses", ItPark());

        Assert.Equal(("IT Park", "+998901234567", true), (created.Name, created.ContactPhone, created.Active));
        Assert.Equal((41.3409, 69.3346), (created.Lat, created.Lng));
        Assert.Equal(("2", "3", "305", "Oshxona yonida", "Qo'ng'iroq qiling"), (created.Entrance, created.Floor, created.Apartment, created.Landmark, created.Note));
        Assert.Equal([created.Id], (await api.GetAsync<List<AddressResponse>>("/api/cook/addresses")).Select(address => address.Id));

        var updated = await api.PutAsync<AddressResponse>($"/api/cook/addresses/{created.Id}", ItPark(contactPhone: null));
        Assert.Null(updated.ContactPhone);

        var archived = await api.PostAsync<AddressResponse>($"/api/cook/addresses/{created.Id}/archive", new { });
        Assert.False(archived.Active);
        Assert.Empty(await api.GetAsync<List<AddressResponse>>("/api/cook/addresses"));
        Assert.Single(await api.GetAsync<List<AddressResponse>>("/api/cook/addresses?active=false"));
        Assert.True((await api.PostAsync<AddressResponse>($"/api/cook/addresses/{created.Id}/restore", new { })).Active);
    }

    [Theory]
    [InlineData("", 41.3, 69.3, null)]
    [InlineData("IT Park", 91.0, 69.3, null)]
    [InlineData("IT Park", 41.3, null, null)]
    [InlineData("IT Park", null, null, "12")]
    public async Task Address_InvalidFields_Return400(string name, double? lat, double? lng, string? contactPhone)
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var response = await api.Client.PostAsJsonAsync(
            "/api/cook/addresses", new { name, lat, lng, contactPhone }, CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>SPEC "Manzillar va xarita": a shared address always has a map point.</summary>
    [Fact]
    public async Task Address_WithoutPoint_Is400PointRequired()
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var response = await api.Client.PostAsJsonAsync(
            "/api/cook/addresses", new { name = "IT Park", addressText = "Mirzo Ulug'bek" }, CookApi.Json, Ct);

        await AssertCodeAsync(response, HttpStatusCode.BadRequest, "address_point_required");
    }

    // ---- Personal addresses of phone customers (plan decision 6) ----

    [Fact]
    public async Task PhoneCustomer_PersonalAddress_TextWithoutPoint_IsListedOnlyUnderTheCustomer()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var customer = await api.PostAsync<CookCustomerResponse>("/api/cook/customers", new { name = "Malika", phone = "90 555 12 34" });

        var home = await api.PostAsync<PersonalAddressResponse>(
            $"/api/cook/customers/{customer.Id}/addresses", new { name = "Uy", addressText = "Chilonzor 5-kvartal, 12-uy", floor = "4" });
        var edited = await api.PutAsync<PersonalAddressResponse>(
            $"/api/cook/customers/{customer.Id}/addresses/{home.Id}", new { name = "Uy", addressText = "Chilonzor 5-kvartal, 14-uy", lat = 41.28, lng = 69.2 });

        Assert.Equal((customer.Id, "Uy", (double?)null, "4"), (home.CookCustomerId, home.Name, home.Lat, home.Floor));
        Assert.Equal(("Chilonzor 5-kvartal, 14-uy", (double?)41.28), (edited.AddressText, edited.Lat));
        Assert.Equal([home.Id], (await api.GetAsync<List<PersonalAddressResponse>>($"/api/cook/customers/{customer.Id}/addresses")).Select(row => row.Id));
        Assert.Empty(await api.GetAsync<List<AddressResponse>>("/api/cook/addresses"));
        Assert.Empty(await api.GetAsync<List<AddressResponse>>("/api/cook/addresses?active=false"));
        Assert.True((await api.GetAsync<CookCustomerResponse>($"/api/cook/customers/{customer.Id}")).ManagedByCook);
    }

    [Fact]
    public async Task PhoneCustomer_PersonalAddress_WithoutTextOrPoint_Is400()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var customer = await api.PostAsync<CookCustomerResponse>("/api/cook/customers", new { name = "Malika", phone = "90 555 12 35" });

        using var response = await api.Client.PostAsJsonAsync($"/api/cook/customers/{customer.Id}/addresses", new { name = "Uy" }, CookApi.Json, Ct);

        await AssertCodeAsync(response, HttpStatusCode.BadRequest, "address_text_required");
    }

    [Fact]
    public async Task TelegramCustomer_ManagesTheirOwnAddresses_TheCookOnlySeesThem()
    {
        var world = await Customers.CustomerApi.SeedWorldAsync(fixture.Services);
        var customer = await Customers.CustomerApi.CustomerAsync(fixture.Services, world);
        using (var own = fixture.CreateClient(customer.Token))
        {
            using var created = await own.PostAsJsonAsync("/api/customer/addresses", Customers.CustomerApi.AddressBody("Uyim"), Ct);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        using var cook = fixture.CreateClient(Customers.CustomerApi.CookToken(fixture.Services, world.Cook));
        using var add = await cook.PostAsJsonAsync(
            $"/api/cook/customers/{customer.ProfileId}/addresses", new { name = "Uy", addressText = "Chilonzor" }, CookApi.Json, Ct);
        using var list = await cook.GetAsync($"/api/cook/customers/{customer.ProfileId}/addresses", Ct);

        await AssertCodeAsync(add, HttpStatusCode.Conflict, "customer_manages_addresses");
        Assert.Equal(["Uyim"], (await list.Content.ReadFromJsonAsync<List<PersonalAddressResponse>>(CookApi.Json, Ct))!.Select(row => row.Name));
    }

    [Fact]
    public async Task PersonalAddressId_IsUnknownToSharedAddressRoutes()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var customer = await api.PostAsync<CookCustomerResponse>("/api/cook/customers", new { name = "Malika", phone = "90 555 12 36" });
        var home = await api.PostAsync<PersonalAddressResponse>(
            $"/api/cook/customers/{customer.Id}/addresses", new { name = "Uy", addressText = "Chilonzor" });

        HttpResponseMessage[] notFound =
        [
            await api.Client.GetAsync($"/api/cook/addresses/{home.Id}", Ct),
            await api.Client.PutAsJsonAsync($"/api/cook/addresses/{home.Id}", ItPark(), CookApi.Json, Ct),
            await api.Client.PostAsJsonAsync($"/api/cook/addresses/{home.Id}/archive", new { }, Ct),
        ];
        using var other = await api.Client.PostAsJsonAsync(
            "/api/cook/customers", new { name = "Boshqa", phone = "90 555 12 37", addressId = home.Id }, CookApi.Json, Ct);

        Assert.All(notFound, response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        Assert.Equal(HttpStatusCode.BadRequest, other.StatusCode);
    }

    private static async Task AssertCodeAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {body}");
        Assert.Contains($"\"code\":\"{code}\"", body.Replace(" ", "", StringComparison.Ordinal));
    }

    // ---- Isolation ----

    [Fact]
    public async Task OtherCooksAddress_Returns404Everywhere()
    {
        using var a = await CookApi.CreateAsync(fixture);
        using var b = await CookApi.CreateAsync(fixture);
        var addressB = await b.PostAsync<AddressResponse>("/api/cook/addresses", ItPark());

        HttpResponseMessage[] responses =
        [
            await a.Client.GetAsync($"/api/cook/addresses/{addressB.Id}", Ct),
            await a.Client.PutAsJsonAsync($"/api/cook/addresses/{addressB.Id}", ItPark(name: "Hijacked"), CookApi.Json, Ct),
            await a.Client.PostAsJsonAsync($"/api/cook/addresses/{addressB.Id}/archive", new { }, Ct),
            await a.Client.PostAsJsonAsync($"/api/cook/addresses/{addressB.Id}/restore", new { }, Ct),
        ];

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        Assert.Empty(await a.GetAsync<List<AddressResponse>>("/api/cook/addresses?active=false"));
        Assert.Equal("IT Park", (await b.GetAsync<AddressResponse>($"/api/cook/addresses/{addressB.Id}")).Name);
    }
}
