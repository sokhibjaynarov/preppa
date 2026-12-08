using Microsoft.EntityFrameworkCore;
using Npgsql;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Menus;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Tests.Orders;

namespace Oshpazim.Infrastructure.Tests.Menus;

/// <summary>
/// CloseDeadlines (SPEC "Background job'lar", "Bonuslar"): the menu, its bonuses and its ledger close in one
/// transaction, once, against real PostgreSQL. Every test seeds its own cook and runs the closer for that cook only.
/// </summary>
public sealed class MenuCloserTests(PostgresFixture fixture)
{
    private const long Plov = 30_000;
    private const long Fee = 5_000;

    private readonly TestClock _clock = new(OrderSeed.Now);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Acceptance: threshold 10 → 10 orders all get free delivery; one cancelled before the deadline → no bonus ----

    [Fact]
    public async Task ThresholdTen_TenOrders_EveryOrderDeliveredFree_ChargedAndRecorded()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 10);
        var rule = await RuleAsync(seed, BonusType.FreeDelivery, 10);
        var orders = await PlaceEachAsync(seed, 10);

        var attempt = await CloseDueAsync(seed);

        Assert.NotNull(attempt?.Closed);
        Assert.Equal((10, 10 * Plov), (attempt.Closed.Orders, attempt.Closed.Total));
        await using var db = fixture.CreateContext(seed.CookId);
        var rows = await db.Orders.Where(order => order.MenuId == seed.MenuId).ToListAsync(Ct);
        Assert.All(rows, order => Assert.Equal((0L, 0L, Plov, OrderStatus.Preparing), (order.DeliveryFee, order.Discount, order.Total, order.Status)));
        var applications = await db.BonusApplications.Where(application => application.MenuId == seed.MenuId).ToListAsync(Ct);
        Assert.Equal(orders.Order(), applications.Select(application => application.OrderId!.Value).Order());
        Assert.All(applications, application => Assert.Equal((rule, seed.AddressId, Fee), (application.RuleId, application.AddressId, application.Amount)));
        var charges = await ChargesAsync(seed);
        Assert.Equal(10, charges.Count);
        Assert.All(charges, charge => Assert.Equal(-Plov, charge.Amount));
    }

    /// <summary>SPEC "Bonuslar": only shared addresses get threshold bonuses; a personal order never gets one.</summary>
    [Fact]
    public async Task ThresholdOne_OrderToAPersonalAddress_NoBonus_TheSharedOneGetsIt()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 2);
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            await db.Cooks.ExecuteUpdateAsync(set => set.SetProperty(cook => cook.DefaultDeliveryFee, 3_000), Ct);
        }

        await RuleAsync(seed, BonusType.FreeDelivery, 1);
        var home = await OrderSeed.AddPersonalAddressAsync(fixture, seed.CookId, seed.Customers[0], Ct);
        OrderResult personal;
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            personal = await new OrderService(db, _clock).PlaceAsync(
                new PlaceOrderRequest(Guid.NewGuid(), seed.MenuId, seed.Customers[0], home, [new OrderLine(seed.PlovItemId, 1)],
                    OrderPaymentMethod.Cash, Comment: null, CreatedBy: seed.OwnerUserId),
                Ct);
        }

        var shared = await PlaceAsync(seed, seed.Customers[1]);

        await CloseDueAsync(seed);

        await using var check = fixture.CreateContext(seed.CookId);
        var fees = await check.Orders.Where(order => order.MenuId == seed.MenuId).ToDictionaryAsync(order => order.Id, order => order.DeliveryFee, Ct);
        Assert.Equal(3_000, fees[personal.Order!.Id]);
        Assert.Equal(0, fees[shared.Order!.Id]);
        var application = Assert.Single(await check.BonusApplications.Where(row => row.MenuId == seed.MenuId).ToListAsync(Ct));
        Assert.Equal(shared.Order.Id, application.OrderId);
    }

    [Fact]
    public async Task ThresholdTen_TenOrdersOneCancelledBeforeDeadline_NoBonusForAnyone()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 10);
        await RuleAsync(seed, BonusType.FreeDelivery, 10);
        var orders = await PlaceEachAsync(seed, 10);
        await CancelAsync(seed, orders[3]);

        await CloseDueAsync(seed);

        await using var db = fixture.CreateContext(seed.CookId);
        var live = await db.Orders.Where(order => order.MenuId == seed.MenuId && order.Status != OrderStatus.Cancelled).ToListAsync(Ct);
        Assert.Equal(9, live.Count);
        Assert.All(live, order => Assert.Equal((Fee, Plov + Fee), (order.DeliveryFee, order.Total)));
        Assert.False(await db.BonusApplications.AnyAsync(application => application.MenuId == seed.MenuId, Ct));

        // The cancelled order is neither charged nor touched by the close.
        var charges = await ChargesAsync(seed);
        Assert.Equal(9, charges.Count);
        Assert.DoesNotContain(orders[3], charges.Select(charge => charge.OrderId!.Value));
        var cancelled = await db.Orders.SingleAsync(order => order.Id == orders[3], Ct);
        Assert.Equal((OrderStatus.Cancelled, Fee), (cancelled.Status, cancelled.DeliveryFee));
    }

    [Fact]
    public async Task ElevenOrdersOneCancelled_TenLeft_BonusApplies()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 11);
        await RuleAsync(seed, BonusType.FreeDelivery, 10);
        var orders = await PlaceEachAsync(seed, 11);
        await CancelAsync(seed, orders[0]);

        await CloseDueAsync(seed);

        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(10, await db.BonusApplications.CountAsync(application => application.MenuId == seed.MenuId, Ct));
        Assert.False(await db.BonusApplications.AnyAsync(application => application.OrderId == orders[0], Ct));
    }

    [Fact]
    public async Task HighestReachedDiscount_InactiveAndOtherAddressRulesIgnored()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 4);
        await RuleAsync(seed, BonusType.Discount, 2, percent: 5);
        var ten = await RuleAsync(seed, BonusType.Discount, 4, percent: 10);
        await RuleAsync(seed, BonusType.Discount, 3, percent: 50, active: false);
        await RuleAsync(seed, BonusType.FreeDelivery, 1, addressId: await AddressAsync(seed, "Bank"));
        await PlaceEachAsync(seed, 4);

        await CloseDueAsync(seed);

        await using var db = fixture.CreateContext(seed.CookId);
        var rows = await db.Orders.Where(order => order.MenuId == seed.MenuId).ToListAsync(Ct);
        Assert.All(rows, order => Assert.Equal((Fee, 3_000L, Plov + Fee - 3_000), (order.DeliveryFee, order.Discount, order.Total)));
        var applications = await db.BonusApplications.Where(application => application.MenuId == seed.MenuId).ToListAsync(Ct);
        Assert.Equal(4, applications.Count);
        Assert.All(applications, application => Assert.Equal((ten, 3_000L), (application.RuleId, application.Amount)));
    }

    [Fact]
    public async Task ZeroTotalOrder_GetsNoLedgerEntry()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 2);
        await RuleAsync(seed, BonusType.Discount, 1, percent: 100);
        await RuleAsync(seed, BonusType.FreeDelivery, 1);
        await PlaceEachAsync(seed, 2);

        var attempt = await CloseDueAsync(seed);

        Assert.Equal((2, 0L, 0), (attempt!.Closed!.Orders, attempt.Closed.Total, attempt.Closed.LedgerEntries));
        Assert.Empty(await ChargesAsync(seed));
    }

    /// <summary>
    /// Step 16: a card receipt the cook confirmed before the close, on an order the close brings to 0 so'm (a 100%
    /// discount and free delivery): no charge, no payment, no ledger entry, the receipt stays unlinked.
    /// </summary>
    [Fact]
    public async Task ZeroTotalOrder_WithAConfirmedReceipt_WritesNothing()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 1);
        await RuleAsync(seed, BonusType.Discount, 1, percent: 100);
        await RuleAsync(seed, BonusType.FreeDelivery, 1);
        var orderId = Assert.Single(await PlaceEachAsync(seed, 1));
        long receiptId;
        await using (var db = fixture.CreateContext(seed.CookId))
        {
            var order = await db.Orders.SingleAsync(row => row.Id == orderId, Ct);
            order.PaidStatus = PaidStatus.Paid; // as a confirm before the close leaves it
            var receipt = new PaymentReceipt
            {
                CookId = seed.CookId,
                CookCustomerId = order.CookCustomerId,
                OrderId = orderId,
                Status = ReceiptStatus.Confirmed,
                AmountAtUpload = order.Total,
                ConfirmedAmount = order.Total,
                ObjectKey = $"{seed.CookId}/{Guid.NewGuid():N}",
                KeyId = "1",
                SizeBytes = 10,
                ClientRequestId = Guid.NewGuid(),
                UploadedBy = seed.OwnerUserId,
                DecidedBy = seed.OwnerUserId,
                DecidedAt = _clock.Now,
            };
            db.PaymentReceipts.Add(receipt);
            await db.SaveChangesAsync(Ct);
            receiptId = receipt.Id;
        }

        var attempt = await CloseDueAsync(seed);

        Assert.Equal((1, 0L, 0), (attempt!.Closed!.Orders, attempt.Closed.Total, attempt.Closed.LedgerEntries));
        await using var check = fixture.CreateContext(seed.CookId);
        Assert.Empty(await check.LedgerEntries.Where(entry => entry.OrderId == orderId).ToListAsync(Ct));
        Assert.Empty(await check.Payments.Where(payment => payment.CookCustomerId == check.Orders.Single(row => row.Id == orderId).CookCustomerId).ToListAsync(Ct));
        Assert.Null((await check.PaymentReceipts.SingleAsync(row => row.Id == receiptId, Ct)).PaymentId);
    }

    [Fact]
    public async Task Close_MenuClosedOnce_EventRecorded_FailureCounterReset()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 1);
        await PlaceEachAsync(seed, 1);
        await using (var setup = fixture.CreateContext(cookId: null))
        {
            await setup.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).Where(menu => menu.Id == seed.MenuId)
                .ExecuteUpdateAsync(set => set.SetProperty(menu => menu.CloseFailures, 2).SetProperty(menu => menu.LastCloseError, "boom"), Ct);
        }

        await CloseDueAsync(seed);

        await using var db = fixture.CreateContext(seed.CookId);
        var menu = await db.DailyMenus.SingleAsync(row => row.Id == seed.MenuId, Ct);
        Assert.Equal((MenuStatus.Closed, 0, (string?)null), (menu.Status, menu.CloseFailures, menu.LastCloseError));
        Assert.Equal(_clock.Now, menu.ClosedAt);
        Assert.Equal(1, await db.Events.CountAsync(row => row.Type == EventType.MenuClosed, Ct));
    }

    [Fact]
    public async Task DraftScheduledAndFutureMenus_AreNotClosed()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        _clock.Now = seed.DeadlineAt.AddSeconds(-1);

        Assert.Null(await CloseNextAsync(seed));
        var draft = await OrderSeed.CreateAsync(fixture, Ct, status: MenuStatus.Draft);
        _clock.Now = draft.DeadlineAt.AddMinutes(1);
        Assert.Null(await CloseNextAsync(draft));
    }

    // ---- Run twice: sequentially, and two runs at once ----

    [Fact]
    public async Task RunTwice_SecondRunFindsNothing()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 3);
        await RuleAsync(seed, BonusType.FreeDelivery, 3);
        await PlaceEachAsync(seed, 3);

        Assert.NotNull((await CloseDueAsync(seed))?.Closed);
        Assert.Null(await CloseNextAsync(seed));

        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(3, (await ChargesAsync(seed)).Count);
        Assert.Equal(3, await db.BonusApplications.CountAsync(application => application.MenuId == seed.MenuId, Ct));
        Assert.Equal(1, await db.Events.CountAsync(row => row.Type == EventType.MenuClosed, Ct));
    }

    [Fact]
    public async Task TwoRunsAtOnce_MenuClosedExactlyOnce()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 5);
        await RuleAsync(seed, BonusType.FreeDelivery, 5);
        await PlaceEachAsync(seed, 5);
        _clock.Now = seed.DeadlineAt.AddSeconds(1);
        var summaries = 0;
        using var start = new Barrier(2);

        var runs = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            start.SignalAndWait(Ct);
            var attempts = new List<CloseAttempt>();
            while (true)
            {
                var tenant = new CookTenant();
                await using var db = fixture.CreateContext(tenant);
                var attempt = await new MenuCloser(db, tenant, _clock).CloseNextDueAsync(
                    attempts.Select(a => a.MenuId).ToList(),
                    [seed.CookId],
                    async (_, _) =>
                    {
                        Interlocked.Increment(ref summaries);
                        await Task.Delay(200, Ct); // hold the lock while the other run looks
                    },
                    Ct);
                if (attempt is null)
                {
                    return attempts;
                }

                attempts.Add(attempt);
            }
        }, Ct)));

        var closes = runs.SelectMany(run => run).ToList();
        Assert.Single(closes);
        Assert.NotNull(closes[0].Closed);
        Assert.Equal(1, summaries);
        await using var check = fixture.CreateContext(seed.CookId);
        Assert.Equal(5, (await ChargesAsync(seed)).Count);
        Assert.Equal(5, await check.BonusApplications.CountAsync(application => application.MenuId == seed.MenuId, Ct));
        Assert.Equal(1, await check.Events.CountAsync(row => row.Type == EventType.MenuClosed, Ct));
    }

    [Fact]
    public async Task OrderInFlight_HoldsTheMenu_CloseSkipsItThenClosesNextRun()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 2);
        await PlaceEachAsync(seed, 1);
        _clock.Now = seed.DeadlineAt.AddSeconds(1);

        // An order transaction that has taken the menu FOR SHARE and not committed yet.
        await using (var connection = new NpgsqlConnection(fixture.ConnectionString))
        {
            await connection.OpenAsync(Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var share = new NpgsqlCommand($"SELECT 1 FROM daily_menus WHERE id = {seed.MenuId} FOR SHARE", connection, transaction))
            {
                await share.ExecuteNonQueryAsync(Ct);
            }

            Assert.Null(await CloseNextAsync(seed)); // SKIP LOCKED: not waited for, not closed twice
            await transaction.CommitAsync(Ct);
        }

        Assert.NotNull((await CloseNextAsync(seed))?.Closed);

        // After the close no customer order gets in.
        var late = await PlaceAsync(seed, seed.Customers[1]);
        Assert.Equal(OrderError.MenuNotOpen, late.Error);
    }

    // ---- A broken menu does not stop the others ----

    [Fact]
    public async Task BrokenMenu_FailsAlone_OtherCookStillClosed()
    {
        var broken = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 1);
        var healthy = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 1);
        await RuleAsync(broken, BonusType.Discount, 1, rawValue: """{"percent": 0}""");
        await PlaceEachAsync(broken, 1);
        await PlaceEachAsync(healthy, 1);
        _clock.Now = broken.DeadlineAt.AddSeconds(1);

        var attempts = new List<CloseAttempt>();
        while (await CloseNextAsync([broken.CookId, healthy.CookId], attempts.Select(a => a.MenuId).ToList()) is { } attempt)
        {
            attempts.Add(attempt);
        }

        Assert.Equal(2, attempts.Count);
        var failed = Assert.Single(attempts, attempt => attempt.Error is not null);
        Assert.Equal((broken.MenuId, (ClosedMenu?)null), (failed.MenuId, failed.Closed));
        Assert.Equal(healthy.MenuId, Assert.Single(attempts, attempt => attempt.Closed is not null).MenuId);

        // Nothing of the broken close was kept.
        await using var db = fixture.CreateContext(broken.CookId);
        Assert.Equal(MenuStatus.Open, (await db.DailyMenus.SingleAsync(menu => menu.Id == broken.MenuId, Ct)).Status);
        Assert.Empty(await ChargesAsync(broken));
        Assert.Equal(OrderStatus.Accepted, (await db.Orders.SingleAsync(Ct)).Status);
    }

    [Fact]
    public async Task RecordFailure_CountsUpAndKeepsTheError()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct);
        var tenant = new CookTenant();
        await using var db = fixture.CreateContext(tenant);
        var closer = new MenuCloser(db, tenant, _clock);

        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        Assert.Equal(1, await closer.RecordFailureAsync(seed.MenuId, seed.CookId, new InvalidOperationException("boom"), Ct));
        Assert.Equal(2, await closer.RecordFailureAsync(seed.MenuId, seed.CookId, new InvalidOperationException("boom"), Ct));
        await transaction.CommitAsync(Ct);

        await using var check = fixture.CreateContext(seed.CookId);
        var menu = await check.DailyMenus.SingleAsync(row => row.Id == seed.MenuId, Ct);
        Assert.Equal((2, "InvalidOperationException: boom"), (menu.CloseFailures, menu.LastCloseError));
    }

    [Fact]
    public async Task CloseNow_ClosesAtOnce_DeadlineBecomesNow()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 1);
        await PlaceEachAsync(seed, 1);
        _clock.Now = seed.DeadlineAt.AddHours(-1);

        var tenant = new CookTenant();
        tenant.SetCook(seed.CookId);
        await using var db = fixture.CreateContext(tenant);
        var (result, closed) = await new MenuCloser(db, tenant, _clock).CloseNowAsync(seed.MenuId, null, Ct);
        var again = await new MenuCloser(db, tenant, _clock).CloseNowAsync(seed.MenuId, null, Ct);

        Assert.Equal(CloseNowResult.Closed, result);
        Assert.Equal(1, closed!.LedgerEntries);
        Assert.Equal(CloseNowResult.NotOpen, again.Result);
        await using var check = fixture.CreateContext(seed.CookId);
        var menu = await check.DailyMenus.SingleAsync(row => row.Id == seed.MenuId, Ct);
        Assert.Equal((MenuStatus.Closed, _clock.Now), (menu.Status, menu.DeadlineAt));
    }

    [Fact]
    public async Task CloseNow_AnotherCooksMenu_NotFound()
    {
        var mine = await OrderSeed.CreateAsync(fixture, Ct);
        var theirs = await OrderSeed.CreateAsync(fixture, Ct);
        var tenant = new CookTenant();
        tenant.SetCook(mine.CookId);
        await using var db = fixture.CreateContext(tenant);

        var (result, _) = await new MenuCloser(db, tenant, _clock).CloseNowAsync(theirs.MenuId, null, Ct);

        Assert.Equal(CloseNowResult.NotFound, result);
    }

    // ---- Past the deadline, not closed yet ----

    [Fact]
    public async Task PastDeadlineNotClosed_OrderServiceRefusesEvenTheCook_CloseIfDueClosesOnce()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 2);
        await PlaceEachAsync(seed, 1);
        _clock.Now = seed.DeadlineAt.AddSeconds(1);

        // The service alone never takes an order on an open menu past its deadline, not even the cook's late one:
        // the cook's endpoint closes the menu first (DueMenus).
        Assert.Equal(OrderError.DeadlinePassed, (await PlaceAsync(seed, seed.Customers[1], allowClosedMenu: true)).Error);
        Assert.Equal(OrderError.DeadlinePassed, (await PlaceAsync(seed, seed.Customers[1])).Error);

        var tenant = new CookTenant();
        tenant.SetCook(seed.CookId);
        await using var db = fixture.CreateContext(tenant);
        var closer = new MenuCloser(db, tenant, _clock);
        Assert.True(await closer.CloseIfDueAsync(seed.MenuId, null, Ct));
        Assert.False(await closer.CloseIfDueAsync(seed.MenuId, null, Ct));
        Assert.Single(await ChargesAsync(seed));
        Assert.Null(await CloseNextAsync(seed)); // nothing left for the job

        var late = await PlaceAsync(seed, seed.Customers[1], allowClosedMenu: true);
        Assert.True(late.AfterClose);
    }

    [Fact]
    public async Task CloseIfDue_BeforeDeadlineOrOtherCook_DoesNothing()
    {
        var mine = await OrderSeed.CreateAsync(fixture, Ct);
        var theirs = await OrderSeed.CreateAsync(fixture, Ct);
        _clock.Now = mine.DeadlineAt.AddSeconds(-1);
        var tenant = new CookTenant();
        tenant.SetCook(mine.CookId);
        await using var db = fixture.CreateContext(tenant);
        var closer = new MenuCloser(db, tenant, _clock);

        Assert.False(await closer.CloseIfDueAsync(mine.MenuId, null, Ct));
        _clock.Now = theirs.DeadlineAt.AddSeconds(1);
        Assert.False(await closer.CloseIfDueAsync(theirs.MenuId, null, Ct));
        Assert.Equal(MenuStatus.Open, await MenuStatusAsync(theirs));
    }

    // ---- Late phone order and cancel after the close (step 7 decision 5) ----

    [Fact]
    public async Task LateCookOrder_OnClosedMenu_ChargedAtOnceWithoutBonus_CustomerRefused()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 3);
        await RuleAsync(seed, BonusType.FreeDelivery, 2);
        await PlaceEachAsync(seed, 2);
        await CloseDueAsync(seed);

        var customer = await PlaceAsync(seed, seed.Customers[2]);
        Assert.Equal(OrderError.MenuNotOpen, customer.Error);

        var late = await PlaceAsync(seed, seed.Customers[2], allowClosedMenu: true);

        Assert.Null(late.Error);
        Assert.True(late.AfterClose);
        Assert.Equal((OrderStatus.Preparing, Fee, Plov + Fee), (late.Order!.Status, late.Order.DeliveryFee, late.Order.Total));
        var charge = Assert.Single(await ChargesAsync(seed), entry => entry.OrderId == late.Order.Id);
        Assert.Equal(-(Plov + Fee), charge.Amount);
        await using var db = fixture.CreateContext(seed.CookId);
        Assert.False(await db.BonusApplications.AnyAsync(application => application.OrderId == late.Order.Id, Ct));
        Assert.Equal(2, await db.BonusApplications.CountAsync(Ct)); // the closed menu's bonuses stay as they were
    }

    [Fact]
    public async Task CancelAfterClose_ChargeReversed_BonusesKept_PortionsReleased_OnlyOnce()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: 5, customers: 2);
        await RuleAsync(seed, BonusType.FreeDelivery, 2);
        var orders = await PlaceEachAsync(seed, 2);
        await CloseDueAsync(seed);

        await using (var customerDb = fixture.CreateContext(seed.CookId))
        {
            // Without the cook's permission (the customer's own cancel) a closed order stays: it is "preparing" now.
            Assert.Equal(OrderError.OrderNotEditable, (await new OrderService(customerDb, _clock).CancelAsync(orders[0], Ct)).Error);
        }

        var cancelled = await CancelAsync(seed, orders[0], allowClosedMenu: true);
        var repeat = await CancelAsync(seed, orders[0], allowClosedMenu: true);

        Assert.True(cancelled.AfterClose);
        Assert.Equal(OrderStatus.Cancelled, repeat.Order!.Status);
        await using var db = fixture.CreateContext(seed.CookId);
        var entries = await db.LedgerEntries.Where(entry => entry.OrderId == orders[0]).OrderBy(entry => entry.Id).ToListAsync(Ct);
        Assert.Equal([(LedgerEntryType.OrderCharge, -Plov), (LedgerEntryType.Adjustment, Plov)], entries.Select(entry => (entry.Type, entry.Amount)));
        Assert.Equal(2, await db.BonusApplications.CountAsync(Ct)); // not recomputed: the other order keeps free delivery
        Assert.Equal(0L, (await db.Orders.SingleAsync(order => order.Id == orders[1], Ct)).DeliveryFee);
        Assert.Equal(1, (await db.DailyMenuItems.SingleAsync(item => item.Id == seed.PlovItemId, Ct)).SoldCount);
        Assert.Equal(0, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], Ct)).Total);
    }

    // ---- Helpers ----

    private async Task<CloseAttempt?> CloseDueAsync(OrderSeed seed)
    {
        _clock.Now = seed.DeadlineAt.AddSeconds(1);
        return await CloseNextAsync(seed);
    }

    private Task<CloseAttempt?> CloseNextAsync(OrderSeed seed) => CloseNextAsync([seed.CookId], []);

    private async Task<CloseAttempt?> CloseNextAsync(IReadOnlyCollection<long> cookIds, IReadOnlyCollection<long> skip)
    {
        var tenant = new CookTenant();
        await using var db = fixture.CreateContext(tenant);
        return await new MenuCloser(db, tenant, _clock).CloseNextDueAsync(skip, cookIds, null, Ct);
    }

    private async Task<List<long>> PlaceEachAsync(OrderSeed seed, int count)
    {
        var ids = new List<long>();
        foreach (var customer in seed.Customers.Take(count))
        {
            var result = await PlaceAsync(seed, customer);
            Assert.Null(result.Error);
            ids.Add(result.Order!.Id);
        }

        return ids;
    }

    private async Task<OrderResult> PlaceAsync(OrderSeed seed, long customer, bool allowClosedMenu = false)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderService(db, _clock).PlaceAsync(
            new PlaceOrderRequest(Guid.NewGuid(), seed.MenuId, customer, seed.AddressId, [new OrderLine(seed.PlovItemId, 1)],
                OrderPaymentMethod.Cash, Comment: null, CreatedBy: seed.OwnerUserId) { AllowClosedMenu = allowClosedMenu },
            Ct);
    }

    private async Task<OrderResult> CancelAsync(OrderSeed seed, long orderId, bool allowClosedMenu = false)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderService(db, _clock).CancelAsync(orderId, Ct, allowClosedMenu, seed.OwnerUserId);
    }

    private async Task<MenuStatus> MenuStatusAsync(OrderSeed seed)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await db.DailyMenus.Where(menu => menu.Id == seed.MenuId).Select(menu => menu.Status).SingleAsync(Ct);
    }

    private async Task<List<LedgerEntry>> ChargesAsync(OrderSeed seed)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await db.LedgerEntries.Where(entry => entry.Type == LedgerEntryType.OrderCharge).ToListAsync(Ct);
    }

    private async Task<long> RuleAsync(
        OrderSeed seed, BonusType type, int threshold, int? percent = null, long? addressId = null, bool active = true, string? rawValue = null)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        var rule = new BonusRule
        {
            CookId = seed.CookId,
            AddressId = addressId,
            Type = type,
            Threshold = threshold,
            Active = active,
            Value = rawValue ?? (percent is int p ? $$"""{"percent": {{p}}}""" : null),
        };
        db.BonusRules.Add(rule);
        await db.SaveChangesAsync(Ct);
        return rule.Id;
    }

    private async Task<long> AddressAsync(OrderSeed seed, string name)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        var address = new Domain.Cooks.Address { CookId = seed.CookId, Name = name, Lat = 41.3111, Lng = 69.2797, DeliveryFee = Fee };
        db.Addresses.Add(address);
        await db.SaveChangesAsync(Ct);
        return address.Id;
    }
}
