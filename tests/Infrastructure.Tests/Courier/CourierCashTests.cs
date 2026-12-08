using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Audit;
using Oshpazim.Infrastructure.Courier;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Tests.Orders;

namespace Oshpazim.Infrastructure.Tests.Courier;

/// <summary>
/// Step 13 (SPEC "Kuryer" 6–7, decisions 11–13): the courier's cash is a pending payment for one order; the balance
/// changes only when the cook confirms it; no customer credit.
/// </summary>
public sealed class CourierCashTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<CourierCashResult> EnterAsync(CourierSeed world, CourierScope scope, int customer, long amount, Guid? request = null)
    {
        await using var db = fixture.CreateContext(world.CookId);
        return await new CourierCash(db, world.Clock).EnterAsync(scope, world.Orders[customer], amount, request ?? Guid.NewGuid(), Ct);
    }

    private async Task<CourierConfirmResult> ConfirmAsync(CourierSeed world, long paymentId)
    {
        await using var db = fixture.CreateContext(world.CookId);
        return await new CourierPaymentConfirmations(db, world.Clock).ConfirmAsync(paymentId, AuditActor.Cook(world.Seed.OwnerUserId), Ct);
    }

    [Fact]
    public async Task Entered_IsPending_BalanceUnchanged_ConfirmedSettlesThatOrder()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId);
        var total = await world.TotalAsync(fixture, 0, Ct);
        var debt = await world.DebtAsync(fixture, 0, Ct);
        Assert.Equal(total, debt);

        var entered = await EnterAsync(world, scope, 0, total);

        Assert.Null(entered.Error);
        Assert.True(entered.Created);
        var payment = entered.Payment!;
        Assert.Equal((PaymentStatus.Pending, scope.LinkId, world.Orders[0], (long?)null), (payment.Status, payment.CourierLinkId, payment.OrderId, payment.CreatedBy));
        Assert.Equal(debt, await world.DebtAsync(fixture, 0, Ct));
        await using (var db = fixture.CreateContext(world.CookId))
        {
            Assert.False(await db.LedgerEntries.AnyAsync(entry => entry.PaymentId == payment.Id, Ct));
            var audit = await db.AuditLog.SingleAsync(row => row.Action == "courier_cash_entered" && row.CookId == world.CookId, Ct);
            Assert.Equal((AuditActorType.Courier, scope.LinkId), (audit.ActorType, audit.CourierLinkId));
        }

        var confirmed = await ConfirmAsync(world, payment.Id);

        Assert.Null(confirmed.Error);
        Assert.Equal(0, await world.DebtAsync(fixture, 0, Ct));
        await using var after = fixture.CreateContext(world.CookId);
        Assert.Equal(PaymentStatus.Confirmed, (await after.Payments.SingleAsync(row => row.Id == payment.Id, Ct)).Status);
        Assert.Equal(PaidStatus.Paid, (await after.Orders.SingleAsync(order => order.Id == world.Orders[0], Ct)).PaidStatus);
        var entry = await after.LedgerEntries.SingleAsync(row => row.PaymentId == payment.Id, Ct);
        Assert.Equal((LedgerEntryType.Payment, total, world.Orders[0], (long?)world.Seed.OwnerUserId), (entry.Type, entry.Amount, entry.OrderId, entry.CreatedBy));

        // A second confirm (double tap) writes nothing more.
        Assert.Null((await ConfirmAsync(world, payment.Id)).Error);
        Assert.Equal(1, await after.LedgerEntries.CountAsync(row => row.PaymentId == payment.Id, Ct));
    }

    /// <summary>
    /// 2026-12-08: what the customer sees as unpaid drops as soon as the courier takes the cash; the cook's number waits
    /// for the confirm, and a reject brings the customer's back.
    /// </summary>
    [Fact]
    public async Task CustomersUnpaid_CountsTheCouriersCash_TheCooksWaitsForTheConfirm()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId);
        var total = await world.TotalAsync(fixture, 0, Ct);
        var customer = world.Seed.Customers[0];

        var part = (await EnterAsync(world, scope, 0, 10_000)).Payment!;
        await using (var db = fixture.CreateContext(world.CookId))
        {
            Assert.Equal(total - 10_000, await CustomerDebt.ForCustomerAsync(db, customer, Ct));
            Assert.Equal(total, (await CustomerDebt.ComputeAsync(db, customer, Ct)).Total);
        }

        await using (var db = fixture.CreateContext(world.CookId))
        {
            Assert.Null((await new CourierPaymentConfirmations(db, world.Clock).RejectAsync(part.Id, AuditActor.Cook(world.Seed.OwnerUserId), Ct)).Error);
        }

        await using (var db = fixture.CreateContext(world.CookId))
        {
            Assert.Equal(total, await CustomerDebt.ForCustomerAsync(db, customer, Ct));
        }

        var all = (await EnterAsync(world, scope, 0, total)).Payment!;
        await using (var db = fixture.CreateContext(world.CookId))
        {
            Assert.Equal(0, await CustomerDebt.ForCustomerAsync(db, customer, Ct));
            Assert.Equal(total, (await CustomerDebt.ComputeAsync(db, customer, Ct)).Total);
        }

        Assert.Null((await ConfirmAsync(world, all.Id)).Error);
        await using var after = fixture.CreateContext(world.CookId);
        Assert.Equal((0L, 0L), (await CustomerDebt.ForCustomerAsync(after, customer, Ct), (await CustomerDebt.ComputeAsync(after, customer, Ct)).Total));
    }

    [Fact]
    public async Task Confirm_SettlesTheCouriersOrder_NotTheOldestDebt()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        await OrderSeed.AddLedgerEntryAsync(fixture, world.CookId, world.Seed.Customers[0], -50_000, Ct); // an older debt
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId);
        var part = await EnterAsync(world, scope, 0, 10_000);

        Assert.Null((await ConfirmAsync(world, part.Payment!.Id)).Error);

        await using var db = fixture.CreateContext(world.CookId);
        Assert.Equal(10_000, await OrderLedger.PaidAsync(db, world.Orders[0], Ct));
        Assert.Equal(PaidStatus.Unpaid, (await db.Orders.SingleAsync(order => order.Id == world.Orders[0], Ct)).PaidStatus);
    }

    [Fact]
    public async Task Refusals_AboveRemaining_Zero_NotCash_OutsideLink()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId);
        var total = await world.TotalAsync(fixture, 0, Ct);

        var above = await EnterAsync(world, scope, 0, total + 1);
        Assert.Equal((CourierCashError.ExceedsRemaining, total), (above.Error, above.Remaining));
        Assert.Equal(CourierCashError.InvalidAmount, (await EnterAsync(world, scope, 0, 0)).Error);
        Assert.Equal(CourierCashError.InvalidAmount, (await EnterAsync(world, scope, 0, -5)).Error);
        Assert.Equal(CourierCashError.NotCash, (await EnterAsync(world, scope, 1, 1_000)).Error); // a card order
        Assert.Equal(CourierCashError.NotFound, (await EnterAsync(world, scope, 2, 1_000)).Error); // the Bank is not on the link
        await using var db = fixture.CreateContext(world.CookId);
        Assert.Equal(0, await db.Payments.CountAsync(Ct));
    }

    [Fact]
    public async Task SameRequest_OnePayment_ANewEntry_CorrectsThePending()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId);
        var request = Guid.NewGuid();

        var first = await EnterAsync(world, scope, 0, 20_000, request);
        var repeat = await EnterAsync(world, scope, 0, 20_000, request);
        Assert.False(repeat.Created);
        Assert.Equal(first.Payment!.Id, repeat.Payment!.Id);

        var corrected = await EnterAsync(world, scope, 0, 30_000);
        Assert.Equal(first.Payment.Id, corrected.Payment!.Id);
        await using var db = fixture.CreateContext(world.CookId);
        Assert.Equal(30_000, (await db.Payments.SingleAsync(Ct)).Amount);
    }

    [Fact]
    public async Task Reject_DeletesThePending_BalanceUnchanged_Audited()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId);
        var debt = await world.DebtAsync(fixture, 0, Ct);
        var payment = (await EnterAsync(world, scope, 0, 5_000)).Payment!;

        await using (var db = fixture.CreateContext(world.CookId))
        {
            Assert.Null((await new CourierPaymentConfirmations(db, world.Clock).RejectAsync(payment.Id, AuditActor.Cook(world.Seed.OwnerUserId), Ct)).Error);
        }

        await using var check = fixture.CreateContext(world.CookId);
        Assert.Equal(0, await check.Payments.CountAsync(Ct));
        Assert.Equal(debt, await world.DebtAsync(fixture, 0, Ct));
        Assert.True(await check.AuditLog.AnyAsync(row => row.Action == "courier_payment_rejected" && row.CookId == world.CookId, Ct));
        Assert.Equal(CourierConfirmError.NotFound, (await new CourierPaymentConfirmations(check, world.Clock).ConfirmAsync(payment.Id, AuditActor.Cook(world.Seed.OwnerUserId), Ct)).Error);
    }

    [Fact]
    public async Task Confirm_WhenTheOrderWasPaidMeanwhile_IsRefused_NothingWritten()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId);
        var total = await world.TotalAsync(fixture, 0, Ct);
        var payment = (await EnterAsync(world, scope, 0, total)).Payment!;
        await using (var db = fixture.CreateContext(world.CookId))
        {
            var paid = await new CustomerPayments(db, world.Clock).RecordAsync(world.Seed.Customers[0], Guid.NewGuid(), total - 1_000, PaymentMethod.Cash, null, AuditActor.Cook(world.Seed.OwnerUserId), Ct);
            Assert.Null(paid.Error);
        }

        var result = await ConfirmAsync(world, payment.Id);

        Assert.Equal((CourierConfirmError.ExceedsDebt, 1_000L), (result.Error, result.MaxAmount));
        await using var check = fixture.CreateContext(world.CookId);
        Assert.Equal(PaymentStatus.Pending, (await check.Payments.SingleAsync(row => row.Id == payment.Id, Ct)).Status);
        Assert.Equal(1_000, await world.DebtAsync(fixture, 0, Ct));
    }

    [Fact]
    public async Task CookMarkPaid_WithAPendingCourierPayment_IsRefused()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId);
        await EnterAsync(world, scope, 0, 5_000);

        await using var db = fixture.CreateContext(world.CookId);
        var payments = new OrderPayments(db, world.Clock);
        Assert.Equal(PaymentError.PendingCourierPayments, (await payments.MarkAddressCashPaidAsync(world.MenuId, world.ItParkId, AuditActor.Cook(world.Seed.OwnerUserId), Ct)).Error);
        Assert.Equal(PaymentError.PendingCourierPayments, (await payments.MarkOrderPaidAsync(world.Orders[0], PaymentMethod.Cash, AuditActor.Cook(world.Seed.OwnerUserId), Ct)).Error);
        Assert.Equal(PaidStatus.Unpaid, (await db.Orders.SingleAsync(order => order.Id == world.Orders[0], Ct)).PaidStatus);
        Assert.Equal(1, await db.Payments.CountAsync(Ct));
    }

    [Fact]
    public async Task CancellingTheOrder_DropsItsPendingCourierPayment()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId);
        await EnterAsync(world, scope, 0, 5_000);

        await using var db = fixture.CreateContext(world.CookId);
        Assert.Null((await new OrderService(db, world.Clock).CancelAsync(world.Orders[0], Ct, allowClosedMenu: true, actorUserId: world.Seed.OwnerUserId)).Error);
        Assert.Equal(0, await db.Payments.CountAsync(Ct));
        Assert.Equal(0, await world.DebtAsync(fixture, 0, Ct));
    }

    [Fact]
    public async Task ConfirmAll_ConfirmsEachPendingOfTheLink_AndAfterExpiryStillWorks()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId, world.BankId, world.HomeId);
        await EnterAsync(world, scope, 0, 10_000);
        await EnterAsync(world, scope, 2, 20_000);
        await EnterAsync(world, scope, 3, 30_000);
        world.Clock.Now = world.Clock.Now.AddHours(30);

        await using var db = fixture.CreateContext(world.CookId);
        var results = await new CourierPaymentConfirmations(db, world.Clock).ConfirmAllAsync(scope.LinkId, AuditActor.Cook(world.Seed.OwnerUserId), Ct);

        Assert.Equal(3, results.Count);
        Assert.All(results, result => Assert.Null(result.Error));
        Assert.Equal(0, await db.Payments.CountAsync(payment => payment.Status == PaymentStatus.Pending, Ct));
    }

    [Fact]
    public async Task Reconciliation_ExpectedMarkedDifference_BeforeAndAfterConfirm()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var scope = await world.LinkAsync(fixture, Ct, world.ItParkId, world.HomeId);
        var expected = await world.TotalAsync(fixture, 0, Ct) + await world.TotalAsync(fixture, 3, Ct); // cash only: the credit order is out
        var first = await EnterAsync(world, scope, 0, 10_000);
        await EnterAsync(world, scope, 3, 20_000);

        CourierLinkTotals Totals(Dictionary<long, CourierLinkTotals> all) => all[scope.LinkId];
        await using (var db = fixture.CreateContext(world.CookId))
        {
            var before = Totals(await new CourierReconciliation(db).ForMenuAsync(world.MenuId, Ct));
            Assert.Equal((expected, 30_000L, 30_000L, 0L, expected - 30_000), (before.Expected, before.Marked, before.Pending, before.Confirmed, before.Difference));
        }

        Assert.Null((await ConfirmAsync(world, first.Payment!.Id)).Error);

        await using var after = fixture.CreateContext(world.CookId);
        var totals = Totals(await new CourierReconciliation(after).ForMenuAsync(world.MenuId, Ct));
        Assert.Equal((expected, 30_000L, 20_000L, 10_000L, expected - 30_000), (totals.Expected, totals.Marked, totals.Pending, totals.Confirmed, totals.Difference));
    }
}
