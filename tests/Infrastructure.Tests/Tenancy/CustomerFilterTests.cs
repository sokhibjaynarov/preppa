using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Infrastructure.Tests.Tenancy;

/// <summary>
/// Change 2: in a customer's own Mini App session the customer-owned tables show only that customer's rows, so an
/// endpoint that forgets to scope a query still leaks nothing. Cook A's graph has one customer with an order, its line,
/// ledger entries and a payment; the shared user is a customer of A with none of those.
/// </summary>
public sealed class CustomerFilterTests(IsolationFixture data) : IClassFixture<IsolationFixture>
{
    /// <summary>Tables a customer session narrows to the customer's own rows.</summary>
    private static readonly Type[] CustomerOwned = [typeof(Address), typeof(CookCustomer), typeof(Order), typeof(OrderItem), typeof(LedgerEntry), typeof(OrderItemBonus), typeof(Payment), typeof(PaymentReceipt)];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void CustomerOwnedTables_HaveTheCustomerFilter()
    {
        var filtered = TenantModel.Model.GetEntityTypes()
            .Where(entityType => entityType.GetDeclaredQueryFilters().Any(filter => filter.Key == CustomerFilter.Name))
            .Select(entityType => entityType.ClrType.Name)
            .Order();

        Assert.Equal(CustomerOwned.Select(type => type.Name).Order(), filtered);
    }

    [Fact]
    public async Task OtherCustomer_SeesNoneOfTheCustomersOrdersLinesLedgerOrPayments()
    {
        await using var db = data.Postgres.CreateCustomerContext(data.A.CookId, data.SharedUserId);

        Assert.Empty(await db.Orders.ToListAsync(Ct));
        Assert.Empty(await db.OrderItems.ToListAsync(Ct));
        Assert.Empty(await db.LedgerEntries.ToListAsync(Ct));
        Assert.Empty(await db.Payments.ToListAsync(Ct));
        Assert.Empty(await db.PaymentReceipts.ToListAsync(Ct));
        var profile = Assert.Single(await db.CookCustomers.ToListAsync(Ct));
        Assert.Equal(data.SharedUserId, profile.UserId);

        // Users: the customer themself and the cook's owner, never the cook's other customers.
        var users = await db.Users.Select(user => user.Id).ToListAsync(Ct);
        Assert.Equal(new[] { data.A.OwnerUserId, data.SharedUserId }.Order(), users.Order());
    }

    [Fact]
    public async Task TheCustomer_SeesTheirOwnRows()
    {
        await using var db = data.Postgres.CreateCustomerContext(data.A.CookId, data.A.CustomerUserId);

        Assert.Equal([data.A.OrderId], await db.Orders.Select(order => order.Id).ToListAsync(Ct));
        Assert.NotEmpty(await db.OrderItems.ToListAsync(Ct));
        Assert.NotEmpty(await db.LedgerEntries.ToListAsync(Ct));
        Assert.Equal([data.A.PaymentId], await db.Payments.Select(payment => payment.Id).ToListAsync(Ct));
        Assert.Equal([data.A.OrderId], await db.PaymentReceipts.Select(receipt => receipt.OrderId).ToListAsync(Ct));
        Assert.Equal([data.A.CookCustomerId], await db.CookCustomers.Select(profile => profile.Id).ToListAsync(Ct));
    }

    /// <summary>
    /// The cook's public site: the menus and dishes, and no row of any customer-owned table, not even a shared address.
    /// </summary>
    [Fact]
    public async Task Visitor_SeesTheMenuAndNobodysRows()
    {
        await using var db = data.Postgres.CreateVisitorContext(data.A.CookId);

        Assert.Equal([data.A.MenuId], await db.DailyMenus.Select(menu => menu.Id).ToListAsync(Ct));
        Assert.Equal([data.A.DishId], await db.Dishes.Select(dish => dish.Id).ToListAsync(Ct));
        Assert.Empty(await db.Addresses.ToListAsync(Ct));
        Assert.Empty(await db.CookCustomers.ToListAsync(Ct));
        Assert.Empty(await db.Orders.ToListAsync(Ct));
        Assert.Empty(await db.OrderItems.ToListAsync(Ct));
        Assert.Empty(await db.OrderItemBonuses.ToListAsync(Ct));
        Assert.Empty(await db.LedgerEntries.ToListAsync(Ct));
        Assert.Empty(await db.Payments.ToListAsync(Ct));
        Assert.Empty(await db.PaymentReceipts.ToListAsync(Ct));
        Assert.Equal([data.A.OwnerUserId], await db.Users.Select(user => user.Id).ToListAsync(Ct));
    }

    [Fact]
    public async Task TheCookAndPlatformCode_AreNotNarrowed()
    {
        await using var cook = data.Postgres.CreateContext(data.A.CookId);
        Assert.Equal(2, await cook.CookCustomers.CountAsync(Ct)); // the customer and the shared user
        Assert.Equal([data.A.OrderId], await cook.Orders.Select(order => order.Id).ToListAsync(Ct));

        await using var platform = data.Postgres.CreateContext(cookId: null);
        Assert.True(await platform.Orders.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(order => order.Id == data.B.OrderId, Ct));
    }

    [Fact]
    public async Task AggregateBypass_KeepsTheTenant()
    {
        await using var db = data.Postgres.CreateCustomerContext(data.A.CookId, data.SharedUserId);

        var ids = await db.Orders.IgnoreQueryFilters([CustomerFilter.Name]).Select(order => order.Id).ToListAsync(Ct);

        Assert.Equal([data.A.OrderId], ids); // cook A's order counts; cook B's never
        Assert.DoesNotContain(data.B.OrderId, ids);
    }

    [Fact]
    public async Task Addresses_SharedOnesAndOnlyTheCustomersOwnPersonalOnes()
    {
        await using (var other = data.Postgres.CreateCustomerContext(data.A.CookId, data.SharedUserId))
        {
            var ids = await other.Addresses.Select(address => address.Id).ToListAsync(Ct);
            Assert.Equal([data.A.AddressId], ids); // the shared one; not the other customer's personal one
            Assert.Null(await other.Addresses.FirstOrDefaultAsync(address => address.Id == data.A.PersonalAddressId, Ct));
            Assert.Null(await other.Addresses.FirstOrDefaultAsync(address => address.Id == data.B.PersonalAddressId, Ct));
        }

        await using var owner = data.Postgres.CreateCustomerContext(data.A.CookId, data.A.CustomerUserId);
        Assert.Equal(
            new[] { data.A.AddressId, data.A.PersonalAddressId }.Order(),
            (await owner.Addresses.Select(address => address.Id).ToListAsync(Ct)).Order());

        await using var cook = data.Postgres.CreateContext(data.A.CookId);
        Assert.Equal(2, await cook.Addresses.CountAsync(Ct)); // the cook sees both, never cook B's
    }
}
