using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Domain.Analytics;
using Preppa.Domain.Finance;
using Preppa.Domain.Orders;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Audit;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Users;

namespace Preppa.Infrastructure.Orders;

public enum CustomerPaymentError
{
    NotFound,

    /// <summary>Not a whole amount above zero (or absurdly large).</summary>
    InvalidAmount,

    /// <summary>Only cash and card transfers are recorded by hand (Click/Payme are stage 3).</summary>
    InvalidMethod,
    InvalidNote,

    /// <summary>More than the customer owes on closed orders (<see cref="CustomerPaymentResult.MaxAmount"/>); no advance payments.</summary>
    ExceedsDebt,

    /// <summary>The client_request_id already belongs to another customer's payment.</summary>
    RequestIdInUse,

    /// <summary>
    /// The client_request_id recorded another amount or method (<see cref="CustomerPaymentResult.Payment"/>): the first
    /// answer was lost and the cook changed the form. Nothing is added; the next payment needs a new id.
    /// </summary>
    AlreadyRecorded,
}

/// <param name="Remaining">What is still owed on the order after this payment.</param>
public sealed record AllocatedOrder(long OrderId, DateOnly MenuDate, long Amount, bool Settles, long Remaining);

public sealed record CustomerPaymentResult
{
    /// <summary>What was recorded, by this request or (a repeat, <see cref="CustomerPaymentError.AlreadyRecorded"/>) an earlier one.</summary>
    public Payment? Payment { get; init; }

    public IReadOnlyList<AllocatedOrder> Allocations { get; init; } = [];

    /// <summary>False when an earlier request with the same client_request_id recorded it.</summary>
    public bool Created { get; init; }

    public CustomerPaymentError? Error { get; init; }

    /// <summary>With <see cref="CustomerPaymentError.ExceedsDebt"/>: the most that can be paid now.</summary>
    public long? MaxAmount { get; init; }

    internal static CustomerPaymentResult Fail(CustomerPaymentError error, long? max = null) => new() { Error = error, MaxAmount = max };
}

/// <summary>An order in the ledger (a charge, or a post-close edit of a 0 so'm order) with something still owed on it.</summary>
public sealed record UnpaidOrder(long OrderId, long MenuId, DateOnly MenuDate, long Total, long Paid)
{
    public long Remaining => Total - Paid;
}

/// <summary>
/// "To'lovni belgilash" by total amount (SPEC "Qarz (balans)", step 10): in one transaction the payment, one
/// <c>payment</c> ledger entry per order it covers (oldest first, <see cref="PaymentAllocation"/>; the last may be
/// partial and stays unpaid), the orders it settles marked paid, one <c>audit_log</c> row and one
/// <c>payment_marked</c> event. Only orders already charged in the ledger (closed menus, late orders) can be paid; the
/// amount is at most the ledger debt. What is paid on an order is read from the ledger (no second column). A repeated
/// client_request_id returns the first payment, or names it when the repeat has another amount or method. Takes
/// <see cref="CustomerLock"/> first, then the orders FOR UPDATE.
/// </summary>
public sealed class CustomerPayments(PreppaDbContext db, TimeProvider clock)
{
    public const int MaxNoteLength = 200;

    /// <summary>A sanity cap far above any real home-cooking debt (1 billion so'm).</summary>
    public const long MaxAmount = 1_000_000_000;

    private const string UniqueViolation = "23505";

    private long CookId => db.CurrentCookId ?? throw new InvalidOperationException("Payments need the cook's tenant.");

    public async Task<CustomerPaymentResult> RecordAsync(
        long cookCustomerId,
        Guid clientRequestId,
        long amount,
        PaymentMethod method,
        string? note,
        AuditActor actor,
        CancellationToken cancellationToken)
    {
        if (amount is <= 0 or > MaxAmount || clientRequestId == Guid.Empty)
        {
            return CustomerPaymentResult.Fail(CustomerPaymentError.InvalidAmount);
        }

        if (method is not (PaymentMethod.Cash or PaymentMethod.Card))
        {
            return CustomerPaymentResult.Fail(CustomerPaymentError.InvalidMethod);
        }

        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note is { Length: > MaxNoteLength })
        {
            return CustomerPaymentResult.Fail(CustomerPaymentError.InvalidNote);
        }

        if (!await db.CookCustomers.Kept().AnyAsync(customer => customer.Id == cookCustomerId, cancellationToken))
        {
            return CustomerPaymentResult.Fail(CustomerPaymentError.NotFound);
        }

        try
        {
            return await RecordLockedAsync(cookCustomerId, clientRequestId, amount, method, note, actor, cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: UniqueViolation })
        {
            // The same request id for another customer at the same moment (the customer lock serializes only one).
            db.ChangeTracker.Clear();
            return await RepeatAsync(cookCustomerId, clientRequestId, amount, method, cancellationToken)
                ?? CustomerPaymentResult.Fail(CustomerPaymentError.RequestIdInUse);
        }
    }

    /// <summary>The customer's charged orders with something still owed, oldest first (menu date, then id).</summary>
    public static async Task<IReadOnlyList<UnpaidOrder>> UnpaidOrdersAsync(
        PreppaDbContext db, long cookCustomerId, CancellationToken cancellationToken) =>
        (await ChargedOrdersAsync(db, cookCustomerId, cancellationToken)).Where(order => order.Remaining > 0).ToList();

    private static async Task<List<UnpaidOrder>> ChargedOrdersAsync(
        PreppaDbContext db, long cookCustomerId, CancellationToken cancellationToken)
    {
        var ledger = db.LedgerEntries;
        return await db.Orders
            .Where(order => order.CookCustomerId == cookCustomerId && order.Status != OrderStatus.Cancelled
                && ledger.Any(entry => entry.OrderId == order.Id
                    && (entry.Type == LedgerEntryType.OrderCharge || entry.Type == LedgerEntryType.Adjustment)))
            .Join(db.DailyMenus, order => order.MenuId, menu => menu.Id, (order, menu) => new { order, menu.Date })
            .OrderBy(row => row.Date).ThenBy(row => row.order.Id)
            .Select(row => new UnpaidOrder(
                row.order.Id,
                row.order.MenuId,
                row.Date,
                row.order.Total,
                ledger.Where(entry => entry.OrderId == row.order.Id
                        && (entry.Type == LedgerEntryType.Payment || entry.Type == LedgerEntryType.Refund))
                    .Sum(entry => (long?)entry.Amount) ?? 0))
            .ToListAsync(cancellationToken);
    }

    private async Task<CustomerPaymentResult> RecordLockedAsync(
        long cookCustomerId,
        Guid clientRequestId,
        long amount,
        PaymentMethod method,
        string? note,
        AuditActor actor,
        CancellationToken cancellationToken)
    {
        var cookId = CookId;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CustomerLock.TakeAsync(db, cookCustomerId, cancellationToken);

        if (await RepeatAsync(cookCustomerId, clientRequestId, amount, method, cancellationToken) is { } repeat)
        {
            return repeat;
        }

        if (await db.Payments.AnyAsync(payment => payment.ClientRequestId == clientRequestId, cancellationToken))
        {
            return CustomerPaymentResult.Fail(CustomerPaymentError.RequestIdInUse);
        }

        var before = await CustomerDebt.ComputeAsync(db, cookCustomerId, cancellationToken);
        var unpaid = await UnpaidOrdersAsync(db, cookCustomerId, cancellationToken);
        var max = Math.Min(Math.Max(0, -before.LedgerBalance), unpaid.Sum(order => order.Remaining));
        if (amount > max)
        {
            return CustomerPaymentResult.Fail(CustomerPaymentError.ExceedsDebt, max);
        }

        var allocations = PaymentAllocation.Allocate(
            unpaid.Select(order => new AllocationOrder(order.OrderId, order.MenuDate, order.Remaining)), amount);
        var ids = allocations.Select(line => line.OrderId).Order().ToArray();
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM orders WHERE id = ANY({ids}) AND cook_id = {cookId} ORDER BY id FOR UPDATE", cancellationToken);

        var payment = new Payment
        {
            CookId = cookId,
            CookCustomerId = cookCustomerId,
            Amount = amount,
            Method = method,
            Status = PaymentStatus.Confirmed,
            Note = note,
            CreatedBy = actor.UserId,
            ClientRequestId = clientRequestId,
        };
        db.Payments.Add(payment);
        var settled = allocations.Where(line => line.Settles).Select(line => line.OrderId).ToList();
        foreach (var order in await db.Orders.Where(order => settled.Contains(order.Id)).ToListAsync(cancellationToken))
        {
            order.PaidStatus = PaidStatus.Paid;
        }

        await db.SaveChangesAsync(cancellationToken);

        var byId = unpaid.ToDictionary(order => order.OrderId);
        var lines = allocations
            .Select(line => new AllocatedOrder(line.OrderId, byId[line.OrderId].MenuDate, line.Amount, line.Settles, byId[line.OrderId].Remaining - line.Amount))
            .ToList();
        foreach (var line in lines)
        {
            db.LedgerEntries.Add(new LedgerEntry
            {
                CookId = cookId,
                CookCustomerId = cookCustomerId,
                Type = LedgerEntryType.Payment,
                Amount = line.Amount,
                OrderId = line.OrderId,
                PaymentId = payment.Id,
                CreatedBy = actor.UserId,
            });
        }

        var allocationJson = new JsonArray(lines.Select(line => (JsonNode)new JsonObject
        {
            ["order_id"] = line.OrderId,
            ["amount"] = line.Amount,
            ["settles"] = line.Settles,
        }).ToArray());
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = actor.Type,
            ActorUserId = actor.UserId,
            ImpersonatingCookId = actor.ImpersonatingCookId,
            Reason = actor.Reason,
            CookId = cookId,
            Action = "payment_recorded",
            Entity = "cook_customer",
            EntityId = cookCustomerId.ToString(CultureInfo.InvariantCulture),
            Before = new JsonObject { ["debt"] = before.Total }.ToJsonString(),
            After = new JsonObject
            {
                ["debt"] = before.Total - amount,
                ["payment_id"] = payment.Id,
                ["amount"] = amount,
                ["method"] = method.ToString().ToLowerInvariant(),
                ["allocations"] = allocationJson,
            }.ToJsonString(),
            CreatedAt = clock.GetUtcNow(),
        });
        db.Events.Add(new AnalyticsEvent
        {
            CookId = cookId,
            UserId = actor.UserId,
            Type = EventType.PaymentMarked,
            Payload = new JsonObject { ["payment_id"] = payment.Id, ["amount"] = amount, ["orders"] = lines.Count }.ToJsonString(),
        });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new CustomerPaymentResult { Payment = payment, Allocations = lines, Created = true };
    }

    /// <summary>
    /// The payment an earlier request with this id recorded for this customer, with its allocation from the ledger; only
    /// named (<see cref="CustomerPaymentError.AlreadyRecorded"/>) when this request asks for another amount or method.
    /// </summary>
    private async Task<CustomerPaymentResult?> RepeatAsync(
        long cookCustomerId, Guid clientRequestId, long amount, PaymentMethod method, CancellationToken cancellationToken)
    {
        var payment = await db.Payments.AsNoTracking()
            .FirstOrDefaultAsync(row => row.ClientRequestId == clientRequestId && row.CookCustomerId == cookCustomerId, cancellationToken);
        if (payment is null)
        {
            return null;
        }

        if (payment.Amount != amount || payment.Method != method)
        {
            return new CustomerPaymentResult { Error = CustomerPaymentError.AlreadyRecorded, Payment = payment };
        }

        var charged = (await ChargedOrdersAsync(db, cookCustomerId, cancellationToken)).ToDictionary(order => order.OrderId);
        var entries = await db.LedgerEntries.AsNoTracking()
            .Where(entry => entry.PaymentId == payment.Id && entry.OrderId != null)
            .Join(db.Orders, entry => entry.OrderId, order => order.Id, (entry, order) => new { entry.OrderId, entry.Amount, order.MenuId, order.PaidStatus })
            .Join(db.DailyMenus, row => row.MenuId, menu => menu.Id, (row, menu) => new { row.OrderId, row.Amount, row.PaidStatus, menu.Date })
            .OrderBy(row => row.Date).ThenBy(row => row.OrderId)
            .ToListAsync(cancellationToken);
        var lines = entries
            .Select(row => new AllocatedOrder(
                row.OrderId!.Value, row.Date, row.Amount, row.PaidStatus == PaidStatus.Paid,
                charged.TryGetValue(row.OrderId.Value, out var order) ? Math.Max(0, order.Remaining) : 0))
            .ToList();
        return new CustomerPaymentResult { Payment = payment, Allocations = lines, Created = false };
    }
}
