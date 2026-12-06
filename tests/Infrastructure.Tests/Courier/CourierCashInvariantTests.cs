using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Audit;
using Oshpazim.Infrastructure.Courier;
using Oshpazim.Infrastructure.Orders;

namespace Oshpazim.Infrastructure.Tests.Courier;

/// <summary>
/// Step 13 money invariant (plan "Moslik testlari" 1–3): over random courier and cook steps — courier cash entered and
/// corrected, confirmed, rejected, the cook's own "To'landi" and payments, cancels — pending cash never moves a
/// balance, the ledger never goes above zero, no order is paid beyond its total, and the debt is always −ledger.
/// </summary>
public sealed class CourierCashInvariantTests(PostgresFixture fixture)
{
    private const int Steps = 250;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(13)]
    [InlineData(2027)]
    public async Task RandomRun_PendingNeverMovesTheBalance(int randomSeed)
    {
        var random = new Random(randomSeed);
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId, world.BankId, world.HomeId);
        int[] cash = [0, 2, 3];

        for (var step = 0; step < Steps; step++)
        {
            var customer = cash[random.Next(cash.Length)];
            var orderId = world.Orders[customer];
            var debtsBefore = await DebtsAsync(world);
            var roll = random.Next(100);
            string op;
            await using (var db = fixture.CreateContext(world.CookId))
            {
                if (roll < 40)
                {
                    op = "enter";
                    var result = await new CourierCash(db, world.Clock).EnterAsync(scope, orderId, random.Next(1, 40) * 1_000, Guid.NewGuid(), Ct);
                    Assert.True(result.Error is null or CourierCashError.ExceedsRemaining or CourierCashError.NothingOwed, $"step {step}: {result.Error}");
                }
                else if (roll < 65)
                {
                    op = "confirm";
                    if (await PendingOfAsync(db, orderId) is long id)
                    {
                        var result = await new CourierPaymentConfirmations(db, world.Clock).ConfirmAsync(id, AuditActor.Cook(world.Seed.OwnerUserId), Ct);
                        Assert.True(result.Error is null or CourierConfirmError.ExceedsDebt, $"step {step}: {result.Error}");
                    }
                }
                else if (roll < 75)
                {
                    op = "reject";
                    if (await PendingOfAsync(db, orderId) is long id)
                    {
                        Assert.Null((await new CourierPaymentConfirmations(db, world.Clock).RejectAsync(id, AuditActor.Cook(world.Seed.OwnerUserId), Ct)).Error);
                    }
                }
                else if (roll < 85)
                {
                    op = "cook-paid";
                    var result = await new OrderPayments(db, world.Clock).MarkOrderPaidAsync(orderId, PaymentMethod.Cash, AuditActor.Cook(world.Seed.OwnerUserId), Ct);
                    Assert.True(result.Error is null or PaymentError.PendingCourierPayments or PaymentError.OrderCancelled, $"step {step}: {result.Error}");
                }
                else if (roll < 97)
                {
                    op = "cook-amount";
                    var unpaid = await CustomerPayments.UnpaidOrdersAsync(db, world.Seed.Customers[customer], Ct);
                    if (unpaid.Sum(order => order.Remaining) is > 0 and var owed)
                    {
                        var result = await new CustomerPayments(db, world.Clock).RecordAsync(
                            world.Seed.Customers[customer], Guid.NewGuid(), random.NextInt64(1, owed + 1), PaymentMethod.Cash, null, AuditActor.Cook(world.Seed.OwnerUserId), Ct);
                        Assert.Null(result.Error);
                    }
                }
                else
                {
                    op = "cancel";
                    var result = await new OrderService(db, world.Clock).CancelAsync(orderId, Ct, allowClosedMenu: true, actorUserId: world.Seed.OwnerUserId);
                    Assert.Null(result.Error);
                }
            }

            await using var check = fixture.CreateContext(world.CookId);
            var debts = await DebtsAsync(world);
            if (op is "enter" or "reject")
            {
                Assert.Equal(debtsBefore, debts);
            }

            foreach (var index in cash)
            {
                var ledger = await check.LedgerEntries.Where(entry => entry.CookCustomerId == world.Seed.Customers[index]).SumAsync(entry => entry.Amount, Ct);
                Assert.True(ledger <= 0, $"step {step} ({op}): ledger {ledger} > 0");
                Assert.Equal(-ledger, debts[index]);
                var order = await check.Orders.AsNoTracking().SingleAsync(row => row.Id == world.Orders[index], Ct);
                var paid = await OrderLedger.PaidAsync(check, order.Id, Ct);
                Assert.True(paid >= 0 && paid <= (order.Status == OrderStatus.Cancelled ? 0 : order.Total), $"step {step} ({op}): paid {paid} on {order.Total}");
                Assert.Equal(paid > 0 && paid == order.Total && order.Status != OrderStatus.Cancelled, order.PaidStatus == PaidStatus.Paid);
                var pending = await check.Payments.CountAsync(payment => payment.OrderId == order.Id && payment.Status == PaymentStatus.Pending, Ct);
                Assert.True(pending <= 1);
                Assert.True(order.Status != OrderStatus.Cancelled || pending == 0, $"step {step}: pending on a cancelled order");
            }
        }
    }

    [Fact]
    public async Task CourierConfirm_AndCookMarkPaid_InParallel_PayTheOrderOnce()
    {
        for (var round = 0; round < 5; round++)
        {
            var world = await CourierSeed.CreateAsync(fixture, Ct);
            var scope = await world.LinkAsync(fixture, Ct, world.ItParkId);
            var total = await world.TotalAsync(fixture, 0, Ct);
            long paymentId;
            await using (var db = fixture.CreateContext(world.CookId))
            {
                paymentId = (await new CourierCash(db, world.Clock).EnterAsync(scope, world.Orders[0], total, Guid.NewGuid(), Ct)).Payment!.Id;
            }

            async Task Confirm()
            {
                await using var db = fixture.CreateContext(world.CookId);
                await new CourierPaymentConfirmations(db, world.Clock).ConfirmAsync(paymentId, AuditActor.Cook(world.Seed.OwnerUserId), Ct);
            }

            async Task Reject()
            {
                await using var db = fixture.CreateContext(world.CookId);
                await new CourierPaymentConfirmations(db, world.Clock).RejectAsync(paymentId, AuditActor.Cook(world.Seed.OwnerUserId), Ct);
            }

            async Task CookPays()
            {
                await using var db = fixture.CreateContext(world.CookId);
                await new OrderPayments(db, world.Clock).MarkOrderPaidAsync(world.Orders[0], PaymentMethod.Cash, AuditActor.Cook(world.Seed.OwnerUserId), Ct);
            }

            await Task.WhenAll(Confirm(), Confirm(), Reject(), CookPays());

            await using var check = fixture.CreateContext(world.CookId);
            var paid = await OrderLedger.PaidAsync(check, world.Orders[0], Ct);
            Assert.True(paid is 0 || paid == total, $"round {round}: paid {paid}");
            Assert.True(await world.DebtAsync(fixture, 0, Ct) >= 0);
        }
    }

    private static Task<long?> PendingOfAsync(Oshpazim.Infrastructure.Persistence.OshpazimDbContext db, long orderId) =>
        db.Payments.Where(payment => payment.OrderId == orderId && payment.Status == PaymentStatus.Pending)
            .Select(payment => (long?)payment.Id).FirstOrDefaultAsync(Ct);

    private async Task<Dictionary<int, long>> DebtsAsync(CourierSeed world)
    {
        await using var db = fixture.CreateContext(world.CookId);
        var result = new Dictionary<int, long>();
        foreach (var index in new[] { 0, 2, 3 })
        {
            result[index] = (await CustomerDebt.ComputeAsync(db, world.Seed.Customers[index], null, Ct)).Total;
        }

        return result;
    }
}
