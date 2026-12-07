using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Analytics;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Infrastructure.Menus;

/// <param name="Orders">Live (not cancelled) orders of the menu.</param>
/// <param name="Total">Their final total after the bonuses, whole so'm.</param>
/// <param name="LedgerEntries">Order charges written (orders with a total above 0).</param>
public sealed record ClosedMenu(long MenuId, long CookId, int Orders, long Total, int BonusApplications, int LedgerEntries);

/// <summary>One menu the deadline job tried: <see cref="Closed"/> on success, else <see cref="Error"/> (all rolled back).</summary>
public sealed record CloseAttempt(long MenuId, long CookId, ClosedMenu? Closed, Exception? Error);

public enum CloseNowResult
{
    Closed,
    NotFound,

    /// <summary>The menu is not open (draft, scheduled, already closed, delivered or cancelled).</summary>
    NotOpen,
}

/// <summary>
/// Closes a menu (SPEC "Background job'lar", "Bonuslar, to'lov va qarz hisobi"): in one transaction, with the menu
/// locked FOR UPDATE, it applies the address bonuses (<see cref="AddressBonuses"/>) to the live orders, records each in
/// <c>bonus_applications</c>, moves the orders to "preparing", writes an <c>order_charge</c> ledger entry for every
/// order with a total above 0 (every payment method: cash counts as debt until the cook marks it paid), sets the menu
/// <c>closed</c> (open → closed happens once) and records <c>menu_closed</c>. The caller's <c>beforeCommit</c> (the
/// summary for the cook, through the outbox) commits with it or not at all.
/// Lock order: orders take the menu FOR SHARE first, so the close waits for orders in flight and no order can slip in
/// after the bonuses are computed.
/// </summary>
public sealed class MenuCloser(OshpazimDbContext db, CookTenant tenant, TimeProvider clock)
{
    /// <summary>
    /// The deadline job: claims the next open menu whose deadline has passed (<c>FOR UPDATE SKIP LOCKED</c>, so two
    /// runs never take the same menu, and a menu an order still holds is left for the next run) and closes it.
    /// Null when no menu is due. A failure is rolled back and returned, never thrown, so the caller can count it.
    /// </summary>
    /// <param name="skip">Menus this run already tried: a failing menu is retried next run, not in a loop.</param>
    /// <param name="onlyCookIds">Only these cooks' menus (tests share one database); empty: every cook.</param>
    public async Task<CloseAttempt?> CloseNextDueAsync(
        IReadOnlyCollection<long> skip,
        IReadOnlyCollection<long> onlyCookIds,
        Func<ClosedMenu, CancellationToken, Task>? beforeCommit,
        CancellationToken cancellationToken)
    {
        if (tenant.CookId is not null)
        {
            throw new InvalidOperationException("The deadline job claims menus across cooks: it needs a scope without a tenant.");
        }

        var now = clock.GetUtcNow();
        var skipIds = skip.ToArray();
        var cookIds = onlyCookIds.ToArray();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Platform code: the claim is across cooks on purpose (there is no tenant yet); the menu's cook becomes the
        // scope's tenant right after, so everything else runs under the tenant filter.
        var claimed = await db.Database.SqlQuery<long>($"""
            SELECT id AS "Value" FROM daily_menus
            WHERE status = 'open' AND deadline_at <= {now}
              AND NOT (id = ANY({skipIds}))
              AND (cardinality({cookIds}) = 0 OR cook_id = ANY({cookIds}))
            ORDER BY deadline_at, id
            LIMIT 1
            FOR UPDATE SKIP LOCKED
            """).ToListAsync(cancellationToken);
        if (claimed is not [var menuId])
        {
            return null;
        }

        var cookId = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.Id == menuId).Select(menu => menu.CookId).SingleAsync(cancellationToken);
        tenant.SetCook(cookId);

        try
        {
            var closed = await CloseLockedAsync(menuId, now, beforeCommit, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new CloseAttempt(menuId, cookId, closed, null);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            return new CloseAttempt(menuId, cookId, null, exception);
        }
    }

    /// <summary>
    /// "Qabulni hozir yopish": the cook's own open menu closes at once (the deadline becomes now), in this request.
    /// Waits for orders in flight (FOR UPDATE, not SKIP LOCKED). Needs the cook's tenant.
    /// </summary>
    public async Task<(CloseNowResult Result, ClosedMenu? Closed)> CloseNowAsync(
        long menuId, Func<ClosedMenu, CancellationToken, Task>? beforeCommit, CancellationToken cancellationToken)
    {
        var cookId = tenant.CookId ?? throw new InvalidOperationException("Closing now needs the cook's tenant.");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM daily_menus WHERE id = {menuId} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        var menu = await db.DailyMenus.AsNoTracking().FirstOrDefaultAsync(row => row.Id == menuId, cancellationToken);
        if (menu is null)
        {
            return (CloseNowResult.NotFound, null);
        }

        if (menu.Status != MenuStatus.Open)
        {
            return (CloseNowResult.NotOpen, null);
        }

        var closed = await CloseLockedAsync(menuId, clock.GetUtcNow(), beforeCommit, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (CloseNowResult.Closed, closed);
    }

    /// <summary>
    /// The cook acts on a menu whose deadline has passed but which the job has not closed yet: it is closed now, by the
    /// same path as the job, so the action can follow as an after-close one. Waits for orders in flight (FOR UPDATE).
    /// False when the menu is not open or its deadline has not passed (nothing to close; the job may have closed it).
    /// Needs the cook's tenant.
    /// </summary>
    public async Task<bool> CloseIfDueAsync(
        long menuId, Func<ClosedMenu, CancellationToken, Task>? beforeCommit, CancellationToken cancellationToken)
    {
        var cookId = tenant.CookId ?? throw new InvalidOperationException("Closing a due menu needs the cook's tenant.");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM daily_menus WHERE id = {menuId} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        var now = clock.GetUtcNow();
        var due = await db.DailyMenus.AsNoTracking()
            .AnyAsync(menu => menu.Id == menuId && menu.Status == MenuStatus.Open && menu.DeadlineAt <= now, cancellationToken);
        if (!due)
        {
            return false;
        }

        await CloseLockedAsync(menuId, now, beforeCommit, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return true;
    }

    /// <summary>The close itself; the menu is locked FOR UPDATE in the current transaction and the tenant is its cook.</summary>
    private async Task<ClosedMenu> CloseLockedAsync(
        long menuId, DateTimeOffset now, Func<ClosedMenu, CancellationToken, Task>? beforeCommit, CancellationToken cancellationToken)
    {
        var menu = await db.DailyMenus.SingleAsync(row => row.Id == menuId, cancellationToken);
        if (menu.Status != MenuStatus.Open)
        {
            throw new InvalidOperationException($"Menu {menuId} is {menu.Status}, not open.");
        }

        var orders = await db.Orders
            .Where(order => order.MenuId == menuId && order.Status != OrderStatus.Cancelled)
            .OrderBy(order => order.Id)
            .ToListAsync(cancellationToken);
        var rules = (await db.BonusRules.AsNoTracking().Where(rule => rule.Active).OrderBy(rule => rule.Id).ToListAsync(cancellationToken))
            .Select(BonusRuleValue.ToInput)
            .ToList();
        // Bonuses only on shared addresses (SPEC "Bonuslar"); a personal order neither counts nor gets one.
        var addressIds = orders.Select(order => order.AddressId).Distinct().ToList();
        var shared = (await db.Addresses.AsNoTracking()
                .Where(address => addressIds.Contains(address.Id) && address.Kind == AddressKind.Shared)
                .Select(address => address.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();
        var bonuses = AddressBonuses.Apply(
                orders.Select(order => new BonusOrder(
                    order.Id, order.AddressId, order.Subtotal, order.DeliveryFee, shared.Contains(order.AddressId))).ToList(),
                rules)
            .ToDictionary(bonus => bonus.OrderId);

        var applications = 0;
        var charges = 0;
        foreach (var order in orders)
        {
            var bonus = bonuses[order.Id];
            order.DeliveryFee = bonus.DeliveryFee;
            order.Discount = bonus.Discount;
            order.Total = bonus.Total;
            if (order.Status == OrderStatus.Accepted)
            {
                order.Status = OrderStatus.Preparing;
            }

            foreach (var applied in bonus.Applied)
            {
                db.BonusApplications.Add(new BonusApplication
                {
                    CookId = menu.CookId,
                    RuleId = applied.RuleId,
                    MenuId = menuId,
                    AddressId = order.AddressId,
                    OrderId = order.Id,
                    Amount = applied.Amount,
                });
                applications++;
            }

            // A 0 so'm order gets no ledger entry at all.
            if (order.Total > 0)
            {
                db.LedgerEntries.Add(new LedgerEntry
                {
                    CookId = menu.CookId,
                    CookCustomerId = order.CookCustomerId,
                    Type = LedgerEntryType.OrderCharge,
                    Amount = -order.Total,
                    OrderId = order.Id,
                });
                charges++;
            }
        }

        charges += await PayConfirmedReceiptsAsync(menu.CookId, orders, cancellationToken);

        if (menu.DeadlineAt > now)
        {
            menu.DeadlineAt = now; // closed early ("Qabulni hozir yopish")
        }

        menu.Status = MenuStatus.Closed;
        menu.ClosedAt = now;
        menu.CloseFailures = 0;
        menu.LastCloseError = null;

        var closed = new ClosedMenu(menuId, menu.CookId, orders.Count, orders.Sum(order => order.Total), applications, charges);
        db.Events.Add(new AnalyticsEvent
        {
            CookId = menu.CookId,
            Type = EventType.MenuClosed,
            Payload = new JsonObject
            {
                ["menu_id"] = menuId,
                ["orders"] = closed.Orders,
                ["total"] = closed.Total,
                ["bonus_applications"] = applications,
            }.ToJsonString(),
        });
        await db.SaveChangesAsync(cancellationToken);

        if (beforeCommit is not null)
        {
            await beforeCommit(closed, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        return closed;
    }

    /// <summary>
    /// Step 16 (SPEC "Karta cheki" 2): a receipt the cook confirmed before the close becomes the order's payment now, after
    /// its charge: <c>payments</c> (card, by the confirming cook) and a ledger <c>payment</c> of what the customer
    /// transferred (<c>confirmed_amount</c>); above the final total (a bonus, or the cook shrank the order) the excess is
    /// refunded at once (no customer credit); below it the order is unpaid again and the difference stays owed. Cancelled
    /// and 0 so'm orders get nothing. Returns the ledger entries written.
    /// </summary>
    private async Task<int> PayConfirmedReceiptsAsync(long cookId, List<Order> orders, CancellationToken cancellationToken)
    {
        var byId = orders.Where(order => order.Total > 0).ToDictionary(order => order.Id);
        var ids = byId.Keys.ToList();
        var receipts = await db.PaymentReceipts
            .Where(receipt => ids.Contains(receipt.OrderId) && receipt.Status == ReceiptStatus.Confirmed && receipt.PaymentId == null)
            .OrderBy(receipt => receipt.OrderId)
            .ToListAsync(cancellationToken);
        var written = new List<(PaymentReceipt Receipt, Payment Payment)>();
        foreach (var receipt in receipts)
        {
            if (receipt.ConfirmedAmount is not > 0)
            {
                continue;
            }

            var payment = new Payment
            {
                CookId = cookId,
                CookCustomerId = receipt.CookCustomerId,
                Amount = receipt.ConfirmedAmount.Value,
                Method = PaymentMethod.Card,
                Status = PaymentStatus.Confirmed,
                CreatedBy = receipt.DecidedBy,
            };
            db.Payments.Add(payment);
            written.Add((receipt, payment));
        }

        if (written.Count == 0)
        {
            return 0;
        }

        await db.SaveChangesAsync(cancellationToken);
        var entries = 0;
        foreach (var (receipt, payment) in written)
        {
            var order = byId[receipt.OrderId];
            receipt.PaymentId = payment.Id;
            db.LedgerEntries.Add(new LedgerEntry
            {
                CookId = cookId,
                CookCustomerId = order.CookCustomerId,
                Type = LedgerEntryType.Payment,
                Amount = payment.Amount,
                OrderId = order.Id,
                PaymentId = payment.Id,
                CreatedBy = receipt.DecidedBy,
            });
            entries++;
            if (payment.Amount > order.Total)
            {
                db.LedgerEntries.Add(new LedgerEntry
                {
                    CookId = cookId,
                    CookCustomerId = order.CookCustomerId,
                    Type = LedgerEntryType.Refund,
                    Amount = order.Total - payment.Amount,
                    OrderId = order.Id,
                    CreatedBy = receipt.DecidedBy,
                });
                entries++;
            }

            order.PaidStatus = payment.Amount >= order.Total ? PaidStatus.Paid : PaidStatus.Unpaid;
        }

        return entries;
    }

    /// <summary>A failed close, in its own transaction: the counter grows and the error is kept; returns the new count.</summary>
    public async Task<int?> RecordFailureAsync(long menuId, long cookId, Exception error, CancellationToken cancellationToken)
    {
        var message = string.Create(CultureInfo.InvariantCulture, $"{error.GetType().Name}: {error.Message}");
        if (message.Length > 500)
        {
            message = message[..500];
        }

        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM daily_menus WHERE id = {menuId} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        var menu = await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .SingleAsync(row => row.Id == menuId && row.CookId == cookId, cancellationToken);
        if (menu.Status != MenuStatus.Open)
        {
            return null;
        }

        menu.CloseFailures++;
        menu.LastCloseError = message;
        await db.SaveChangesAsync(cancellationToken);
        return menu.CloseFailures;
    }
}
