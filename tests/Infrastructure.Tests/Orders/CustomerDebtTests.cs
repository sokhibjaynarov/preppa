using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Audit;
using Oshpazim.Infrastructure.Orders;

namespace Oshpazim.Infrastructure.Tests.Orders;

/// <summary>
/// Step 10: the customer list and the reminders compute every customer's debt in one query; it must be exactly the
/// one-customer formula the credit limit and the customer's "Qarzim" use (SPEC "Qarz (balans)").
/// </summary>
public sealed class CustomerDebtTests(PostgresFixture fixture)
{
    private readonly TestClock _clock = new(OrderSeed.Now);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Many_EqualsOneByOne_ForEveryKindOfCustomer()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 6, creditAllowed: true);
        var (later, laterSalad, _, _) = await DebtSeed.AddMenuAsync(fixture, seed, new DateOnly(2026, 12, 4), Ct);
        OrderLine[] salad = [new(seed.SaladItemId, 1)];

        // 0: an open credit order on tomorrow's menu (not in the ledger yet) and a closed cash order today.
        await DebtSeed.PlaceAsync(fixture, seed, _clock, seed.MenuId, seed.Customers[0], salad, OrderPaymentMethod.Cash, Ct);
        await DebtSeed.PlaceAsync(fixture, seed, _clock, later, seed.Customers[0], [new(laterSalad, 2)], OrderPaymentMethod.Credit, Ct);

        // 1: a closed credit order, paid; 2: closed and cancelled after the close; 3: a credit of 7 000 in the ledger.
        var paid = await DebtSeed.PlaceAsync(fixture, seed, _clock, seed.MenuId, seed.Customers[1], salad, OrderPaymentMethod.Credit, Ct);
        var cancelled = await DebtSeed.PlaceAsync(fixture, seed, _clock, seed.MenuId, seed.Customers[2], salad, OrderPaymentMethod.Credit, Ct);
        await OrderSeed.AddLedgerEntryAsync(fixture, seed.CookId, seed.Customers[3], 7_000, Ct);

        // 4: an open credit order cancelled before the close; 5: nothing at all.
        var dropped = await DebtSeed.PlaceAsync(fixture, seed, _clock, later, seed.Customers[4], [new(laterSalad, 1)], OrderPaymentMethod.Credit, Ct);
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            Assert.Null((await new OrderService(db, _clock).CancelAsync(dropped.Id, Ct)).Error);
        }

        _clock.Now = seed.DeadlineAt.AddSeconds(1);
        await DebtSeed.CloseDueAsync(fixture, seed, _clock, Ct);
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            var result = await new OrderPayments(db, _clock).MarkOrderPaidAsync(paid.Id, Domain.Finance.PaymentMethod.Cash, AuditActor.Cook(seed.OwnerUserId), Ct);
            Assert.Equal([paid.Id], result.PaidOrderIds);
        }

        await using (var db = fixture.CreateContext(seed.CookId))
        {
            Assert.Null((await new OrderService(db, _clock).CancelAsync(cancelled.Id, Ct, allowClosedMenu: true)).Error);
        }

        // Another cook's customer with a debt must not show up.
        var other = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null);
        _clock.Now = OrderSeed.Now;
        await DebtSeed.PlaceAsync(fixture, other, _clock, other.MenuId, other.Customers[0], [new(other.SaladItemId, 1)], OrderPaymentMethod.Cash, Ct);
        _clock.Now = other.DeadlineAt.AddSeconds(1);
        await DebtSeed.CloseDueAsync(fixture, other, _clock, Ct);

        await using var cook = fixture.CreateContext(seed.CookId);
        var many = await CustomerDebt.ComputeManyAsync(cook, Ct);

        Assert.DoesNotContain(other.Customers[0], many.Keys);
        foreach (var customer in seed.Customers)
        {
            var one = await CustomerDebt.ComputeAsync(cook, customer, null, Ct);
            Assert.Equal(one, many.GetValueOrDefault(customer, CustomerDebt.None));
        }

        Assert.Equal(17_000 + 29_000, many[seed.Customers[0]].Total);
        Assert.Equal(29_000, many[seed.Customers[0]].OpenCreditOrders);
        Assert.Equal(0, many.GetValueOrDefault(seed.Customers[1], CustomerDebt.None).Total);
        Assert.Equal(0, many.GetValueOrDefault(seed.Customers[2], CustomerDebt.None).Total);
        Assert.Equal((7_000, 0L), (many[seed.Customers[3]].LedgerBalance, many[seed.Customers[3]].Total));
        Assert.Equal(CustomerDebt.None, many.GetValueOrDefault(seed.Customers[5], CustomerDebt.None));
    }
}
