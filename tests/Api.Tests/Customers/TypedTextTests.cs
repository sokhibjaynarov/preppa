using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Customers;

/// <summary>
/// Audit 2026-12-22: what a customer types (name, comment, address) stands in one line of the cook's packing and delivery
/// lists, so a line break in it could pass for another customer's line. It is stored as one line.
/// </summary>
public sealed class TypedTextTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task LineBreaksInANameACommentOrAnAddress_AddNoLinesToTheCooksLists()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world, firstName: "Aziz");
        using var client = fixture.CreateClient(customer.Token);

        using (var renamed = await client.PatchAsJsonAsync("/api/customer/profile", new { firstName = "Aziz\n• Bobur: Plov × 5" }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        }

        long addressId;
        using (var added = await client.PostAsJsonAsync("/api/customer/addresses", new
        {
            clientRequestId = Guid.NewGuid(), name = "Uy\n\nIT Park", lat = 41.2995, lng = 69.2401, addressText = "Chilonzor 9\n• Kamola", note = "Kod 12\r\nQo'ng'iroq",
        }, Ct))
        {
            addressId = (await CustomerApi.ReadAsync<Preppa.Api.Customers.CustomerAddressResponse>(Services, added)).Id;
        }

        using (var placed = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBodyTo(
            addressId, group: null, comment: "Achchiq\r\n• Kamola: Plov × 9", lines: (world.PlovItemId, 1))))
        {
            Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        }

        var name = await WithDbAsync(Services, db => db.Users.IgnoreQueryFilters().Where(user => user.Id == customer.UserId).Select(user => user.FirstName).SingleAsync(Ct));
        var comment = await WithDbAsync(Services, db => db.Orders.IgnoreQueryFilters().Where(order => order.CookCustomerId == customer.ProfileId).Select(order => order.Comment).SingleAsync(Ct));
        var address = await WithDbAsync(Services, db => db.Addresses.IgnoreQueryFilters().SingleAsync(row => row.Id == addressId, Ct));
        Assert.Equal("Aziz • Bobur: Plov × 5", name);
        Assert.Equal("Achchiq • Kamola: Plov × 9", comment);
        Assert.Equal(("Uy IT Park", "Chilonzor 9 • Kamola", "Kod 12 Qo'ng'iroq"), (address.Name, address.AddressText, address.Note));
    }
}
