using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Domain.Analytics;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Menus;
using Preppa.Infrastructure.Orders;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Tests.Orders;

namespace Preppa.Infrastructure.Tests.Menus;

/// <summary>
/// CloseDeadlines (SPEC "Background job'lar"): the menu and its ledger close in one
/// transaction, once, against real PostgreSQL. Every test seeds its own cook and runs the closer for that cook only.
/// </summary>
public sealed class MenuCloserTests(PostgresFixture fixture)
{
    private const long Plov = 30_000;
    private const long Fee = 5_000;

    private readonly TestClock _clock = new(OrderSeed.Now);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Close ----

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
        await PlaceEachAsync(seed, 3);

        Assert.NotNull((await CloseDueAsync(seed))?.Closed);
        Assert.Null(await CloseNextAsync(seed));

        await using var db = fixture.CreateContext(seed.CookId);
        Assert.Equal(3, (await ChargesAsync(seed)).Count);
        Assert.Equal(1, await db.Events.CountAsync(row => row.Type == EventType.MenuClosed, Ct));
    }

    [Fact]
    public async Task TwoRunsAtOnce_MenuClosedExactlyOnce()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 5);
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
        await PlaceEachAsync(broken, 1);
        await PlaceEachAsync(healthy, 1);
        _clock.Now = broken.DeadlineAt.AddSeconds(1);

        // The broken cook's ledger write fails (a trigger for that cook only), so its close fails midway.
        var trigger = $"break_ledger_{broken.CookId}";
        await using (var setup = new NpgsqlConnection(fixture.ConnectionString))
        {
            await setup.OpenAsync(Ct);
            await using var create = new NpgsqlCommand(
                $"CREATE FUNCTION {trigger}() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN IF NEW.cook_id = {broken.CookId} THEN RAISE EXCEPTION 'broken'; END IF; RETURN NEW; END $$; "
                + $"CREATE TRIGGER {trigger} BEFORE INSERT ON ledger_entries FOR EACH ROW EXECUTE FUNCTION {trigger}();",
                setup);
            await create.ExecuteNonQueryAsync(Ct);
        }

        var attempts = new List<CloseAttempt>();
        try
        {
            while (await CloseNextAsync([broken.CookId, healthy.CookId], attempts.Select(a => a.MenuId).ToList()) is { } attempt)
            {
                attempts.Add(attempt);
            }
        }
        finally
        {
            await using var cleanup = new NpgsqlConnection(fixture.ConnectionString);
            await cleanup.OpenAsync(Ct);
            await using var drop = new NpgsqlCommand($"DROP TRIGGER {trigger} ON ledger_entries; DROP FUNCTION {trigger}();", cleanup);
            await drop.ExecuteNonQueryAsync(Ct);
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
    public async Task LateCookOrder_OnClosedMenu_ChargedAtOnce_CustomerRefused()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 3);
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
    }

    [Fact]
    public async Task CancelAfterClose_ChargeReversed_TheOtherOrderKept_PortionsReleased_OnlyOnce()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: 5, customers: 2);
        var orders = await PlaceEachAsync(seed, 2);
        await CloseDueAsync(seed);

        await using (var customerDb = fixture.CreateContext(seed.CookId))
        {
            // Without the cook's permission (the customer's own cancel) a closed order stays: it is "preparing" now.
            Assert.Equal(OrderError.OrderNotEditable, (await new OrderCancellation(customerDb, _clock).CancelAsync(orders[0], Ct)).Error);
        }

        var cancelled = await CancelAsync(seed, orders[0], allowClosedMenu: true);
        var repeat = await CancelAsync(seed, orders[0], allowClosedMenu: true);

        Assert.True(cancelled.AfterClose);
        Assert.Equal(OrderStatus.Cancelled, repeat.Order!.Status);
        await using var db = fixture.CreateContext(seed.CookId);
        var entries = await db.LedgerEntries.Where(entry => entry.OrderId == orders[0]).OrderBy(entry => entry.Id).ToListAsync(Ct);
        Assert.Equal([(LedgerEntryType.OrderCharge, -(Plov + Fee)), (LedgerEntryType.Adjustment, Plov + Fee)], entries.Select(entry => (entry.Type, entry.Amount)));
        Assert.Equal(Fee, (await db.Orders.SingleAsync(order => order.Id == orders[1], Ct)).DeliveryFee); // not recomputed
        Assert.Equal(1, (await db.DailyMenuItems.SingleAsync(item => item.Id == seed.PlovItemId, Ct)).SoldCount);
        Assert.Equal(0, (await CustomerDebt.ComputeAsync(db, seed.Customers[0], Ct)).Total);
    }

    // ---- The close takes the orders as they were placed ----

    /// <summary>The fee and the discount froze when the order was placed: the close reads them, whatever the terms say by then.</summary>
    [Fact]
    public async Task Close_KeepsFeeDiscountAndTotal_AfterTheTermsChanged()
    {
        var seed = await OrderSeed.CreateAsync(fixture, Ct, plovLimit: null, customers: 2);
        var orders = await PlaceEachAsync(seed, 2);
        // An order from before 19-qadam still carries its address bonus.
        await using (var setup = fixture.CreateContext(seed.CookId))
        {
            await setup.Orders.Where(order => order.Id == orders[0]).ExecuteUpdateAsync(
                set => set.SetProperty(order => order.Discount, 3_000).SetProperty(order => order.Total, Plov + Fee - 3_000), Ct);
        }

        await OrderSeed.SetTermsAsync(fixture, seed.CookId, terms => terms.FixedFee = 20_000, Ct);

        await CloseDueAsync(seed);

        await using var db = fixture.CreateContext(seed.CookId);
        var closed = await db.Orders.OrderBy(order => order.Id).ToListAsync(Ct);
        Assert.Equal(
            [(Fee, 3_000L, Plov + Fee - 3_000), (Fee, 0L, Plov + Fee)],
            closed.Select(order => (order.DeliveryFee, order.Discount, order.Total)));
        Assert.Equal([-(Plov + Fee - 3_000), -(Plov + Fee)], (await ChargesAsync(seed)).OrderBy(entry => entry.OrderId).Select(entry => entry.Amount));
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
        return await new OrderPlacement(db, _clock).PlaceAsync(
            new PlaceOrderRequest(Guid.NewGuid(), seed.MenuId, customer, seed.AddressId, [new OrderLine(seed.PlovItemId, 1)],
                OrderPaymentMethod.Cash, Comment: null, CreatedBy: seed.OwnerUserId) { AllowClosedMenu = allowClosedMenu },
            Ct);
    }

    private async Task<OrderResult> CancelAsync(OrderSeed seed, long orderId, bool allowClosedMenu = false)
    {
        await using var db = fixture.CreateContext(seed.CookId);
        return await new OrderCancellation(db, _clock).CancelAsync(orderId, Ct, allowClosedMenu, seed.OwnerUserId);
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

}
