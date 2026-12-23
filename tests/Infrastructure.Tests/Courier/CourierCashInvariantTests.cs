using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Finance;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Audit;
using Preppa.Infrastructure.Courier;
using Preppa.Infrastructure.Orders;

namespace Preppa.Infrastructure.Tests.Courier;

/// <summary>
/// Step 13 money invariant (plan "Moslik testlari" 1–3): over random courier and cook steps — courier cash entered and
/// corrected, confirmed one by one or as the list the cook saw, rejected, the cook's own "To'landi" and payments,
/// cancels — pending cash never moves a balance, the ledger never goes above zero, no order is paid beyond its total, and
/// the debt is always −ledger.
/// </summary>
public sealed class CourierCashInvariantTests(PostgresFixture fixture)
{
    // After some thirty steps everything is paid and nothing can happen any more: many short runs, each with new orders.
    private const int Runs = 10;

    private const int Steps = 30;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(13)]
    [InlineData(2027)]
    public async Task RandomRun_PendingNeverMovesTheBalance(int randomSeed)
    {
        var random = new Random(randomSeed);
        var lists = new Dictionary<string, int>();
        for (var run = 0; run < Runs; run++)
        {
            await RunAsync(random, lists);
        }

        // The runs saw a list of several payments go through and one that was refused.
        Assert.True(lists.GetValueOrDefault("confirmed several") > 0 && lists.GetValueOrDefault("refused several") > 0, string.Join(", ", lists));
    }

    private async Task RunAsync(Random random, Dictionary<string, int> lists)
    {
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
                else if (roll < 53)
                {
                    op = "confirm-listed";
                    var seen = await db.Payments.Where(payment => payment.CourierLinkId == scope.LinkId && payment.Status == PaymentStatus.Pending)
                        .OrderBy(payment => payment.Id).Select(payment => new SeenCourierPayment(payment.Id, payment.Amount)).ToListAsync(Ct);
                    if (seen.Count > 0)
                    {
                        // Now and then the courier corrected one of them after the cook's screen was read.
                        var old = random.Next(4) == 0 ? random.Next(seen.Count) : -1;
                        var sent = seen.Select((payment, index) => index == old ? payment with { Amount = payment.Amount + 1_000 } : payment).ToList();
                        var refused = await new CourierPaymentConfirmations(db, world.Clock).ConfirmListedAsync(scope.LinkId, sent, AuditActor.Cook(world.Seed.OwnerUserId), Ct);
                        Assert.True(refused?.Error is null or CourierConfirmError.AmountChanged or CourierConfirmError.ExceedsDebt, $"step {step}: {refused?.Error}");
                        Assert.True(old < 0 || refused is not null, $"step {step}: a list with an old amount was confirmed");

                        // All of them or none.
                        await using var after = fixture.CreateContext(world.CookId);
                        var ids = seen.Select(payment => payment.Id).ToList();
                        var pending = await after.Payments.CountAsync(payment => ids.Contains(payment.Id) && payment.Status == PaymentStatus.Pending, Ct);
                        Assert.Equal(refused is null ? 0 : seen.Count, pending);
                        Assert.Equal(debtsBefore.Values.Sum() - (refused is null ? seen.Sum(payment => payment.Amount) : 0), (await DebtsAsync(world)).Values.Sum());
                        var outcome = (refused is null ? "confirmed" : "refused") + (seen.Count > 1 ? " several" : " one");
                        lists[outcome] = lists.GetValueOrDefault(outcome) + 1;
                    }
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
                    var result = await new OrderCancellation(db, world.Clock).CancelAsync(orderId, Ct, allowClosedMenu: true, actorUserId: world.Seed.OwnerUserId);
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

    private static Task<long?> PendingOfAsync(Preppa.Infrastructure.Persistence.PreppaDbContext db, long orderId) =>
        db.Payments.Where(payment => payment.OrderId == orderId && payment.Status == PaymentStatus.Pending)
            .Select(payment => (long?)payment.Id).FirstOrDefaultAsync(Ct);

    private async Task<Dictionary<int, long>> DebtsAsync(CourierSeed world)
    {
        await using var db = fixture.CreateContext(world.CookId);
        var result = new Dictionary<int, long>();
        foreach (var index in new[] { 0, 2, 3 })
        {
            result[index] = (await CustomerDebt.ComputeAsync(db, world.Seed.Customers[index], Ct)).Total;
        }

        return result;
    }
}
