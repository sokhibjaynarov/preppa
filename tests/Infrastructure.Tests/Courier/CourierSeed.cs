using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Courier;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Tests.Orders;

namespace Oshpazim.Infrastructure.Tests.Courier;

/// <summary>
/// Step 13: an <see cref="OrderSeed"/> cook with a closed menu. Customer 0 (cash) and customer 1 (credit) at the shared
/// "IT Park"; customer 2 (cash) at the "Bank" shared address; customer 3 (cash) at their personal address. Each order:
/// one plov (30 000) + delivery.
/// </summary>
internal sealed class CourierSeed
{
    public required OrderSeed Seed { get; init; }

    public required TestClock Clock { get; init; }

    public required long BankId { get; init; }

    public required long HomeId { get; init; }

    /// <summary>Order ids by customer index.</summary>
    public required IReadOnlyList<long> Orders { get; init; }

    public long CookId => Seed.CookId;

    public long MenuId => Seed.MenuId;

    public long ItParkId => Seed.AddressId;

    public static async Task<CourierSeed> CreateAsync(PostgresFixture fixture, CancellationToken cancellationToken, bool close = true)
    {
        var seed = await OrderSeed.CreateAsync(fixture, cancellationToken, plovLimit: null, customers: 4, creditAllowed: true);
        var clock = new TestClock(OrderSeed.Now);
        var bank = await OrderSeed.AddSharedAddressAsync(fixture, seed.CookId, cancellationToken);
        var home = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[3], cancellationToken);
        var orders = new List<long>
        {
            (await DebtSeed.PlaceAsync(fixture, seed, clock, seed.MenuId, seed.Customers[0], [new(seed.PlovItemId, 1)], OrderPaymentMethod.Cash, cancellationToken)).Id,
            (await DebtSeed.PlaceAsync(fixture, seed, clock, seed.MenuId, seed.Customers[1], [new(seed.PlovItemId, 1)], OrderPaymentMethod.Credit, cancellationToken)).Id,
            (await DebtSeed.PlaceAsync(fixture, seed, clock, seed.MenuId, seed.Customers[2], [new(seed.PlovItemId, 1)], OrderPaymentMethod.Cash, cancellationToken, bank)).Id,
            (await DebtSeed.PlaceAsync(fixture, seed, clock, seed.MenuId, seed.Customers[3], [new(seed.PlovItemId, 1)], OrderPaymentMethod.Cash, cancellationToken, home)).Id,
        };
        if (close)
        {
            clock.Now = seed.DeadlineAt.AddMinutes(1);
            await DebtSeed.CloseDueAsync(fixture, seed, clock, cancellationToken);
        }

        return new CourierSeed { Seed = seed, Clock = clock, BankId = bank, HomeId = home, Orders = orders };
    }

    public async Task<long> TotalAsync(PostgresFixture fixture, int customer, CancellationToken cancellationToken)
    {
        await using var db = fixture.CreateContext(CookId);
        return await db.Orders.Where(order => order.Id == Orders[customer]).Select(order => order.Total).SingleAsync(cancellationToken);
    }

    public async Task<CourierScope> LinkAsync(PostgresFixture fixture, CancellationToken cancellationToken, params long[] addressIds)
    {
        await using var db = fixture.CreateContext(CookId);
        var result = await new CourierLinks(db, Clock).CreateAsync(MenuId, addressIds, "Jasur", Seed.OwnerUserId, cancellationToken);
        Assert.Null(result.Error);
        return (await CourierLinks.FindActiveAsync(db, result.Link!.Token, Clock.GetUtcNow(), cancellationToken))!;
    }

    public async Task<long> DebtAsync(PostgresFixture fixture, int customer, CancellationToken cancellationToken)
    {
        await using var db = fixture.CreateContext(CookId);
        return (await CustomerDebt.ComputeAsync(db, Seed.Customers[customer], null, cancellationToken)).Total;
    }
}
