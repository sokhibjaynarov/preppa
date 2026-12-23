using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Cooks;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Orders;

namespace Preppa.Infrastructure.Tests.Orders;

/// <summary>
/// SPEC "Mijoz manzili qanday tanlanadi" and "Buyurtmadagi nusxa": which address an order may go to, what it costs
/// (19-qadam: the cook's terms, the same for every address) and the copy (<c>address_snapshot</c>) the order keeps.
/// </summary>
public sealed class OrderServiceAddressTests(PostgresFixture fixture)
{
    private const long Fee = 5_000; // OrderSeed: fixed 5 000

    private readonly TestClock _clock = new(OrderSeed.Now);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly IReadOnlySet<long> NoGroup = new HashSet<long>();

    [Fact]
    public async Task Customer_OwnPersonalAddress_TheTermsFee_FullSnapshot()
    {
        var seed = await SeedAsync();
        var home = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[0], Ct);

        var result = await CustomerPlaceAsync(seed, 0, home, NoGroup);

        Assert.Null(result.Error);
        Assert.Equal((home, Fee, 30_000 + Fee), (result.Order!.AddressId, result.Order.DeliveryFee, result.Order.Total));
        var snapshot = AddressSnapshot.Parse(result.Order.AddressSnapshot);
        Assert.Equal(
            new AddressSnapshot(AddressKind.Personal, "Uy", 41.2995, 69.2401, "Chilonzor 9", "2", "4", "12", "Korzinka yonida", "Domofon 12", null, null),
            snapshot);
    }

    [Fact]
    public async Task Customer_AnotherCustomersPersonal_AnotherCooksOrAnUnlinkedSharedAddress_NotFound()
    {
        var seed = await SeedAsync(customers: 2);
        var other = await SeedAsync();
        var neighbours = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[1], Ct);
        var foreignShared = other.AddressId;
        var unlinkedShared = await OrderSeed.AddSharedAddressAsync(fixture, seed.CookId, Ct);

        foreach (var addressId in new[] { neighbours, foreignShared, unlinkedShared })
        {
            var result = await CustomerPlaceAsync(seed, 0, addressId, NoGroup);
            Assert.Equal(OrderError.AddressNotFound, result.Error);
        }

        // The cook may not send an order to another customer's personal address either.
        Assert.Equal(OrderError.AddressNotFound, (await CookPlaceAsync(seed, 0, neighbours)).Error);
    }

    [Fact]
    public async Task Customer_DefaultSharedWithoutGroup_Or_ASharedLinkedToTheSignedGroup_Ok()
    {
        var seed = await SeedAsync();
        var bank = await OrderSeed.AddSharedAddressAsync(fixture, seed.CookId, Ct);

        var byDefault = await CustomerPlaceAsync(seed, 0, seed.AddressId, NoGroup);
        Assert.Null(byDefault.Error);
        Assert.Equal(Fee, byDefault.Order!.DeliveryFee);
        await CancelAsync(seed, byDefault.Order.Id);

        var byGroup = await CustomerPlaceAsync(seed, 0, bank, new HashSet<long> { bank });
        Assert.Null(byGroup.Error);
        var snapshot = AddressSnapshot.Parse(byGroup.Order!.AddressSnapshot);
        Assert.Equal((AddressKind.Shared, "Bank", "Kotiba", "+998901112233", Fee), (snapshot.Kind, snapshot.Name, snapshot.ContactName, snapshot.ContactPhone, byGroup.Order.DeliveryFee));
    }

    [Fact]
    public async Task Cook_PhoneCustomersAddressWithoutAPoint_Ok()
    {
        var seed = await SeedAsync();
        var typed = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[0], Ct, withPoint: false);

        var result = await CookPlaceAsync(seed, 0, typed);

        Assert.Null(result.Error);
        var snapshot = AddressSnapshot.Parse(result.Order!.AddressSnapshot);
        Assert.Equal((null, "Chilonzor 9"), (snapshot.Lat, snapshot.AddressText));
    }

    [Fact]
    public async Task EditedOrArchivedAddress_OrderKeepsItsCopy_ChangeKeepsItUnlessTheAddressChanges()
    {
        var seed = await SeedAsync();
        var home = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[0], Ct);
        var placed = await CustomerPlaceAsync(seed, 0, home, NoGroup);
        var orderId = placed.Order!.Id;

        await using (var db = fixture.CreateContext(seed.CookId))
        {
            await db.Addresses.Where(address => address.Id == home)
                .ExecuteUpdateAsync(set => set.SetProperty(address => address.AddressText, "Yunusobod 4").SetProperty(address => address.Active, false), Ct);
        }

        await OrderSeed.SetTermsAsync(fixture, seed.CookId, terms => terms.FixedFee = 9_000, Ct);

        Assert.Equal("Chilonzor 9", AddressSnapshot.Parse(await SnapshotAsync(seed, orderId)).AddressText);

        // Same address, only the comment: the copy and the fee stay, even though the address is archived now.
        var comment = await CustomerChangeAsync(seed, 0, orderId, home, NoGroup, (seed.PlovItemId, 1));
        Assert.Null(comment.Error);
        Assert.Equal(Fee, comment.Order!.DeliveryFee);

        // Same address, new lines: the copy stays, the fee follows today's terms (19-qadam, savol 1).
        var sameAddress = await CustomerChangeAsync(seed, 0, orderId, home, NoGroup, (seed.PlovItemId, 2));
        Assert.Null(sameAddress.Error);
        Assert.Equal(9_000, sameAddress.Order!.DeliveryFee);
        Assert.Equal("Chilonzor 9", AddressSnapshot.Parse(await SnapshotAsync(seed, orderId)).AddressText);

        // Moving it to another address: the new copy, the fee by today's terms.
        var moved = await CustomerChangeAsync(seed, 0, orderId, seed.AddressId, NoGroup, (seed.PlovItemId, 2));
        Assert.Null(moved.Error);
        Assert.Equal(9_000, moved.Order!.DeliveryFee);
        Assert.Equal("IT Park", AddressSnapshot.Parse(await SnapshotAsync(seed, orderId)).Name);

        // Back to the archived one: refused like any address the customer may not use.
        Assert.Equal(OrderError.AddressNotFound, (await CustomerChangeAsync(seed, 0, orderId, home, NoGroup, (seed.PlovItemId, 2))).Error);
    }

    private Task<OrderSeed> SeedAsync(int customers = 1) => OrderSeed.CreateAsync(fixture, Ct, customers: customers);

    private async Task<OrderResult> CustomerPlaceAsync(OrderSeed seed, int customer, long addressId, IReadOnlySet<long> groupAddresses)
    {
        await using var db = fixture.CreateCustomerContext(seed.CookId, seed.CustomerUserIds[customer]);
        return await new OrderPlacement(db, _clock).PlaceAsync(
            new PlaceOrderRequest(
                Guid.NewGuid(), seed.MenuId, seed.Customers[customer], addressId, [new OrderLine(seed.PlovItemId, 1)],
                OrderPaymentMethod.Cash, Comment: null, CreatedBy: seed.CustomerUserIds[customer])
            {
                AllowedSharedAddressIds = groupAddresses,
            },
            Ct);
    }

    private async Task<OrderResult> CookPlaceAsync(OrderSeed seed, int customer, long addressId)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderPlacement(db, _clock).PlaceAsync(
            new PlaceOrderRequest(
                Guid.NewGuid(), seed.MenuId, seed.Customers[customer], addressId, [new OrderLine(seed.PlovItemId, 1)],
                OrderPaymentMethod.Cash, Comment: null, CreatedBy: seed.OwnerUserId),
            Ct);
    }

    private async Task<OrderResult> CustomerChangeAsync(
        OrderSeed seed, int customer, long orderId, long addressId, IReadOnlySet<long> groupAddresses, params (long Item, int Qty)[] lines)
    {
        await using var db = fixture.CreateCustomerContext(seed.CookId, seed.CustomerUserIds[customer]);
        return await new OrderChanges(db, _clock).ChangeAsync(
            orderId,
            new ChangeOrderRequest(addressId, [.. lines.Select(line => new OrderLine(line.Item, line.Qty))], OrderPaymentMethod.Cash, Comment: null)
            {
                AllowedSharedAddressIds = groupAddresses,
            },
            Ct);
    }

    private async Task CancelAsync(OrderSeed seed, long orderId)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Null((await new OrderCancellation(db, _clock).CancelAsync(orderId, Ct)).Error);
    }

    private async Task<string> SnapshotAsync(OrderSeed seed, long orderId)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await db.Orders.Where(order => order.Id == orderId).Select(order => order.AddressSnapshot).SingleAsync(Ct);
    }
}
