using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Audit;
using Oshpazim.Infrastructure.Menus;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Infrastructure.Tests.Orders;

/// <summary>The cook's "To'landi" (step 7 decision 2): after the close every order is a charge until it is marked paid.</summary>
public sealed class OrderPaymentsTests(PostgresFixture fixture)
{
    private const long OrderTotal = 12_000 + 5_000; // salad + delivery

    private readonly TestClock _clock = new(OrderSeed.Now);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MarkPaid_PaymentLedgerAuditInOneGo_BalanceBackToZero()
    {
        var (seed, orders) = await ClosedMenuAsync(1);

        var result = await PayAsync(seed, orders[0], PaymentMethod.Card);

        Assert.Equal([orders[0]], result.PaidOrderIds);
        await using var db = fixture.CreateContext(seed.CookId);
        var payment = await db.Payments.SingleAsync(Ct);
        Assert.Equal((OrderTotal, PaymentMethod.Card, PaymentStatus.Confirmed, (long?)seed.OwnerUserId),
            (payment.Amount, payment.Method, payment.Status, payment.CreatedBy));
        var entry = await db.LedgerEntries.SingleAsync(row => row.Type == LedgerEntryType.Payment, Ct);
        Assert.Equal((OrderTotal, (long?)orders[0], (long?)payment.Id), (entry.Amount, entry.OrderId, entry.PaymentId));
        Assert.Equal(PaidStatus.Paid, (await db.Orders.SingleAsync(Ct)).PaidStatus);
        var audit = await db.AuditLog.SingleAsync(Ct);
        Assert.Equal((AuditActorType.Cook, (long?)seed.OwnerUserId, "payment_marked", orders[0].ToString(System.Globalization.CultureInfo.InvariantCulture)),
            (audit.ActorType, audit.ActorUserId, audit.Action, audit.EntityId));
        Assert.Equal(0, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], null, Ct)).Total);
    }

    [Fact]
    public async Task ClosedCashOrder_IsDebtUntilMarkedPaid()
    {
        var (seed, _) = await ClosedMenuAsync(1);

        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(OrderTotal, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], null, Ct)).Total);
    }

    [Fact]
    public async Task PressedTwice_OnePayment()
    {
        var (seed, orders) = await ClosedMenuAsync(1);

        await PayAsync(seed, orders[0], PaymentMethod.Cash);
        var second = await PayAsync(seed, orders[0], PaymentMethod.Cash);

        Assert.Empty(second.PaidOrderIds);
        Assert.Null(second.Error);
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(1, await db.Payments.CountAsync(Ct));
        Assert.Equal(1, await db.LedgerEntries.CountAsync(row => row.Type == LedgerEntryType.Payment, Ct));
    }

    [Fact]
    public async Task PressedTwiceAtOnce_OnePayment()
    {
        var (seed, orders) = await ClosedMenuAsync(1);
        using var start = new Barrier(2);

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            start.SignalAndWait(Ct);
            return await PayAsync(seed, orders[0], PaymentMethod.Cash);
        }, Ct)));

        Assert.Equal(1, results.Sum(result => result.PaidOrderIds.Count));
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(1, await db.Payments.CountAsync(Ct));
    }

    [Fact]
    public async Task AddressAllPaid_OnlyUnpaidCashOrders_TwiceIsHarmless()
    {
        var (seed, orders) = await ClosedMenuAsync(4, [OrderPaymentMethod.Cash, OrderPaymentMethod.Cash, OrderPaymentMethod.Card, OrderPaymentMethod.Cash]);
        await PayAsync(seed, orders[1], PaymentMethod.Cash); // already paid by hand
        await CancelAsync(seed, orders[3]);

        var first = await AddressAsync(seed);
        var second = await AddressAsync(seed);

        Assert.Equal([orders[0]], first.PaidOrderIds);
        Assert.Empty(second.PaidOrderIds);
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(2, await db.Payments.CountAsync(Ct));
        Assert.Equal(PaidStatus.Unpaid, (await db.Orders.SingleAsync(order => order.Id == orders[2], Ct)).PaidStatus);
    }

    [Fact]
    public async Task BeforeClose_Refused()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null);
        var order = await PlaceAsync(seed, seed.Customers[0], OrderPaymentMethod.Cash);

        var result = await PayAsync(seed, order, PaymentMethod.Cash);

        Assert.Equal(PaymentError.MenuNotClosed, result.Error);
    }

    [Fact]
    public async Task CancelledOrder_Refused_AndClickNotAllowed()
    {
        var (seed, orders) = await ClosedMenuAsync(1);
        Assert.Equal(PaymentError.InvalidMethod, (await PayAsync(seed, orders[0], PaymentMethod.Click)).Error);
        await CancelAsync(seed, orders[0]);

        Assert.Equal(PaymentError.OrderCancelled, (await PayAsync(seed, orders[0], PaymentMethod.Cash)).Error);
    }

    [Fact]
    public async Task AnotherCooksOrder_NotFound()
    {
        var (mine, _) = await ClosedMenuAsync(1);
        var (_, theirs) = await ClosedMenuAsync(1);

        Assert.Equal(PaymentError.NotFound, (await PayAsync(mine, theirs[0], PaymentMethod.Cash)).Error);
    }

    private async Task<(OrderSeed Seed, List<long> Orders)> ClosedMenuAsync(int customers, OrderPaymentMethod[]? methods = null)
    {
        _clock.Now = OrderSeed.Now;
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: customers);
        var orders = new List<long>();
        for (var i = 0; i < customers; i++)
        {
            orders.Add(await PlaceAsync(seed, seed.Customers[i], methods?[i] ?? OrderPaymentMethod.Cash));
        }

        _clock.Now = seed.DeadlineAt.AddSeconds(1);
        var tenant = new CookTenant();
        await using var db = fixture.CreateContext(tenant);
        Assert.NotNull((await new MenuCloser(db, tenant, _clock).CloseNextDueAsync([], [seed.CookId], null, Ct))?.Closed);
        return (seed, orders);
    }

    private async Task<long> PlaceAsync(OrderSeed seed, long customer, OrderPaymentMethod method)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        var result = await new OrderService(db, _clock).PlaceAsync(
            new PlaceOrderRequest(Guid.NewGuid(), seed.MenuId, customer, seed.AddressId, [new OrderLine(seed.SaladItemId, 1)],
                method, Comment: null, CreatedBy: seed.OwnerUserId),
            Ct);
        Assert.Null(result.Error);
        return result.Order!.Id;
    }

    private async Task CancelAsync(OrderSeed seed, long orderId)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Null((await new OrderService(db, _clock).CancelAsync(orderId, Ct, allowClosedMenu: true)).Error);
    }

    private async Task<PaymentResult> PayAsync(OrderSeed seed, long orderId, PaymentMethod method)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderPayments(db, _clock).MarkOrderPaidAsync(orderId, method, AuditActor.Cook(seed.OwnerUserId), Ct);
    }

    private async Task<PaymentResult> AddressAsync(OrderSeed seed)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderPayments(db, _clock).MarkAddressCashPaidAsync(seed.MenuId, seed.AddressId, AuditActor.Cook(seed.OwnerUserId), Ct);
    }
}
