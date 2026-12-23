using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Addresses;
using Preppa.Api.Auth;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Outbox;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Orders;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Users;

namespace Preppa.Api.Cooks;

/// <summary>A row of "Mijozlar": the customer as <see cref="CookCustomerResponse"/>, plus what they have not paid (<see cref="CustomerDebt"/>).</summary>
/// <param name="Phone">Masked for a support admin acting as the cook (<see cref="CookViewer.Phone"/>).</param>
/// <param name="Debt">What the customer has not paid yet ("To'lanmagan").</param>
/// <param name="CanMessage">The cook's bot may write to them (Telegram customer who allowed it).</param>
/// <param name="WaitingOrders">Of the orders those whose menu is still open (<see cref="CustomerOrderStats.WaitingCount"/>).</param>
public sealed record CookCustomerListItem(
    long Id, long UserId, string FirstName, string? Phone, long? AddressId, bool ManagedByCook,
    long Debt, long LedgerBalance, bool CanMessage, string? AddressName, int OrderCount, DateOnly? LastOrderDate, int WaitingOrders);

/// <param name="Paid">Paid on it so far (from the ledger); <paramref name="Remaining"/> is what is left.</param>
public sealed record UnpaidOrderView(long OrderId, long MenuId, DateOnly MenuDate, long Total, long Paid, long Remaining);

public sealed record PaymentView(long Id, long Amount, PaymentMethod Method, string? Note, DateTimeOffset CreatedAt);

/// <summary>Cash couriers took from the customer for orders of one menu, not confirmed yet: that menu's "Kuryer" screen confirms it.</summary>
public sealed record PendingCourierMenuView(long MenuId, DateOnly MenuDate, long Amount);

/// <summary>A card receipt the cook has neither accepted nor rejected yet; its order's receipt screen decides.</summary>
/// <param name="Remaining">What is left on the order, so what accepting pays; 0 when it was paid another way meanwhile.</param>
public sealed record PendingReceiptView(long OrderId, long MenuId, DateOnly MenuDate, long Remaining);

/// <summary>The customer card (SPEC "Oshpaz paneli" 8, step 10).</summary>
/// <param name="Phone">Masked for a support admin acting as the cook (<see cref="CookViewer.Phone"/>).</param>
/// <param name="WaitingOrders">Of the orders those whose menu is still open (<see cref="CustomerOrderStats.WaitingCount"/>).</param>
/// <param name="Addresses">The customer's active personal addresses (<see cref="AddressView.ForCook"/>: hidden from an admin).</param>
/// <param name="PendingCourierCash">
/// Cash couriers took that the cook has not confirmed yet, still part of <paramref name="Debt"/>: the payment form warns
/// about it, so that the same cash is not recorded twice.
/// </param>
/// <param name="PendingCourierMenus">The same sum by menu, the oldest first.</param>
/// <param name="PendingReceipts">
/// Every receipt that waits, the oldest menu first, also one for a menu still open: accepting it records its money, so the
/// payment form warns about it too.
/// </param>
public sealed record CustomerDebtDetail(
    long Id,
    string FirstName,
    string? Phone,
    bool ManagedByCook,
    bool CanMessage,
    long Debt,
    long LedgerBalance,
    string? AddressName,
    int OrderCount,
    DateOnly? LastOrderDate,
    int WaitingOrders,
    List<UnpaidOrderView> UnpaidOrders,
    List<PaymentView> Payments,
    List<PersonalAddressResponse> Addresses,
    long PendingCourierCash,
    List<PendingCourierMenuView> PendingCourierMenus,
    List<PendingReceiptView> PendingReceipts);

/// <param name="Amount">Whole so'm; a fraction, exponent or string is refused by the JSON reader (400).</param>
public sealed record RecordPaymentRequest(
    Guid ClientRequestId,
    [property: JsonNumberHandling(JsonNumberHandling.Strict)] long Amount,
    PaymentMethod Method,
    string? Note);

public sealed record AllocationView(long OrderId, DateOnly MenuDate, long Amount, bool Settles, long Remaining);

/// <param name="Debt">The customer's debt after the payment.</param>
public sealed record PaymentRecordedResponse(long PaymentId, long Amount, PaymentMethod Method, List<AllocationView> Allocations, long Debt);

/// <summary>
/// "Mijozlar" (SPEC "Oshpaz paneli" 8, step 10): the customer card and payment by total amount (oldest orders first,
/// partial too: <see cref="CustomerPayments"/>). Every number comes from <see cref="CustomerDebt"/> and the ledger.
/// Another cook's customer is a bare 404.
/// </summary>
public static class CookCustomerDebtEndpoints
{
    public const int PaymentHistory = 20;

    public static IEndpointRouteBuilder MapCookCustomerDebtEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook/customers").RequireCookTenant();
        group.MapGet("{id:long}/debt", DetailAsync);
        group.MapPost("{id:long}/payments", RecordPaymentAsync).RequireRateLimiting(RateLimits.Orders);
        return endpoints;
    }

    /// <summary>The list rows, every customer's debt in one go (<see cref="CustomerDebt.ComputeManyAsync"/>).</summary>
    internal static async Task<List<CookCustomerListItem>> ListAsync(
        PreppaDbContext db, IQueryable<CookCustomer> customers, bool byDebt, bool debtOnly, CookViewer viewer, CancellationToken cancellationToken)
    {
        var byName = !byDebt && !debtOnly;
        if (byName)
        {
            customers = customers.OrderBy(customer => customer.User.FirstName).ThenBy(customer => customer.Id).Take(200);
        }

        var debts = await CustomerDebt.ComputeManyAsync(db, cancellationToken);
        var stats = await CustomerOrderStats.ComputeManyAsync(db, cancellationToken);
        var hasBot = await HasActiveBotAsync(db, cancellationToken);
        var rows = await customers
            .Select(customer => new
            {
                customer.Id, customer.UserId, customer.User.FirstName, customer.User.Phone, customer.DefaultAddressId,
                customer.User.TelegramUserId, customer.CanMessage,
            })
            .ToListAsync(cancellationToken);
        var addressNames = await AddressNamesAsync(db, rows.Select(row => row.DefaultAddressId), viewer, cancellationToken);
        var items = rows.Select(row =>
        {
            var debt = debts.GetValueOrDefault(row.Id, CustomerDebt.None);
            var orders = stats.GetValueOrDefault(row.Id, CustomerOrderStats.None);
            return new CookCustomerListItem(
                row.Id, row.UserId, row.FirstName, viewer.Phone(row.Phone), row.DefaultAddressId, row.TelegramUserId == null,
                debt.Total, debt.LedgerBalance,
                hasBot && row.CanMessage && row.TelegramUserId != null,
                row.DefaultAddressId is long addressId ? addressNames.GetValueOrDefault(addressId) : null,
                orders.OrderCount, orders.LastOrderDate, orders.WaitingCount);
        });
        if (debtOnly)
        {
            items = items.Where(item => item.Debt > 0);
        }

        if (!byName)
        {
            items = items.OrderByDescending(item => item.Debt).ThenBy(item => item.FirstName, StringComparer.CurrentCulture).ThenBy(item => item.Id);
        }

        return items.Take(200).ToList();
    }

    /// <summary>
    /// The names of the customers' default addresses, in one query (active ones only: a deactivated address is no address).
    /// An admin acting as the cook never gets a personal address's name (<see cref="CookViewer.HidesPersonalAddresses"/>).
    /// </summary>
    private static async Task<Dictionary<long, string>> AddressNamesAsync(
        PreppaDbContext db, IEnumerable<long?> addressIds, CookViewer viewer, CancellationToken cancellationToken)
    {
        var ids = addressIds.OfType<long>().Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var hidesPersonal = viewer.HidesPersonalAddresses;
        return await db.Addresses.AsNoTracking()
            .Where(address => ids.Contains(address.Id) && address.Active && (!hidesPersonal || address.Kind == AddressKind.Shared))
            .ToDictionaryAsync(address => address.Id, address => address.Name, cancellationToken);
    }

    internal static async Task<CustomerDebtDetail?> LoadAsync(PreppaDbContext db, long id, CookViewer viewer, CancellationToken cancellationToken)
    {
        var customer = await db.CookCustomers.AsNoTracking().Kept().Where(row => row.Id == id)
            .Select(row => new
            {
                row.Id, row.User.FirstName, row.User.Phone, row.User.TelegramUserId, row.CanMessage, row.DefaultAddressId,
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (customer is null)
        {
            return null;
        }

        var debt = await CustomerDebt.ComputeAsync(db, id, cancellationToken);
        var orders = await CustomerOrderStats.ComputeAsync(db, id, cancellationToken);
        var addressNames = await AddressNamesAsync(db, [customer.DefaultAddressId], viewer, cancellationToken);
        var unpaid = await CustomerPayments.UnpaidOrdersAsync(db, id, cancellationToken);
        // A courier's pending cash (step 13) is not a payment until the cook confirms it.
        var payments = await db.Payments.AsNoTracking().Where(payment => payment.CookCustomerId == id && payment.Status == PaymentStatus.Confirmed)
            .OrderByDescending(payment => payment.CreatedAt).ThenByDescending(payment => payment.Id)
            .Take(PaymentHistory)
            .Select(payment => new PaymentView(payment.Id, payment.Amount, payment.Method, payment.Note, payment.CreatedAt))
            .ToListAsync(cancellationToken);
        var pending = await CustomerDebt.PendingCourierCash(db, id)
            .Join(db.Orders, payment => payment.OrderId, order => order.Id, (payment, order) => new { order.MenuId, payment.Amount })
            .Join(db.DailyMenus, row => row.MenuId, menu => menu.Id, (row, menu) => new { row.MenuId, menu.Date, row.Amount })
            .GroupBy(row => new { row.Date, row.MenuId })
            .OrderBy(menu => menu.Key.Date)
            .Select(menu => new PendingCourierMenuView(menu.Key.MenuId, menu.Key.Date, menu.Sum(row => row.Amount)))
            .ToListAsync(cancellationToken);
        var receipts = await db.PaymentReceipts.AsNoTracking()
            .Where(receipt => receipt.CookCustomerId == id && receipt.Status == ReceiptStatus.Pending)
            .Join(db.Orders, receipt => receipt.OrderId, order => order.Id, (_, order) => order)
            .Join(db.DailyMenus, order => order.MenuId, menu => menu.Id, (order, menu) => new { Order = order, menu.Date })
            .OrderBy(row => row.Date).ThenBy(row => row.Order.Id)
            .ToListAsync(cancellationToken);
        var paid = await OrderLedger.PaidByOrderAsync(db.LedgerEntries, receipts.Select(row => row.Order.Id).ToList(), cancellationToken);
        var addresses = await db.Addresses.AsNoTracking()
            .Where(address => address.Kind == AddressKind.Personal && address.CookCustomerId == id && address.Active)
            .OrderBy(address => address.Name).ThenBy(address => address.Id)
            .ToListAsync(cancellationToken);
        var canMessage = customer.CanMessage && customer.TelegramUserId != null && await HasActiveBotAsync(db, cancellationToken);

        return new CustomerDebtDetail(
            customer.Id, customer.FirstName, viewer.Phone(customer.Phone), customer.TelegramUserId == null, canMessage,
            debt.Total, debt.LedgerBalance,
            customer.DefaultAddressId is long addressId ? addressNames.GetValueOrDefault(addressId) : null, orders.OrderCount, orders.LastOrderDate, orders.WaitingCount,
            unpaid.Select(order => new UnpaidOrderView(order.OrderId, order.MenuId, order.MenuDate, order.Total, order.Paid, order.Remaining)).ToList(),
            payments, addresses.Select(address => AddressView.ForCook(address, viewer)).ToList(),
            pending.Sum(menu => menu.Amount), pending,
            receipts.Select(row => new PendingReceiptView(
                row.Order.Id, row.Order.MenuId, row.Date, OrderDue.Remaining(row.Order, paid.GetValueOrDefault(row.Order.Id)))).ToList());
    }

    internal static Task<bool> HasActiveBotAsync(PreppaDbContext db, CancellationToken cancellationToken) =>
        db.CookBots.AnyAsync(bot => bot.Status == CookBotStatus.Active, cancellationToken);

    private static async Task<Results<Ok<CustomerDebtDetail>, NotFound>> DetailAsync(
        long id, PreppaDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
        await LoadAsync(db, id, viewer, cancellationToken) is { } detail ? TypedResults.Ok(detail) : TypedResults.NotFound();

    private static async Task<Results<Created<PaymentRecordedResponse>, Ok<PaymentRecordedResponse>, NotFound, ProblemHttpResult>> RecordPaymentAsync(
        long id, RecordPaymentRequest request, HttpContext http, PreppaDbContext db, CustomerPayments payments, CancellationToken cancellationToken)
    {
        var result = await payments.RecordAsync(
            id, request.ClientRequestId, request.Amount, request.Method, request.Note, http.GetAuditActor(), cancellationToken);
        switch (result.Error)
        {
            case CustomerPaymentError.NotFound:
                return TypedResults.NotFound();
            case CustomerPaymentError.InvalidAmount or CustomerPaymentError.InvalidMethod or CustomerPaymentError.InvalidNote:
                return CookProblems.BadRequest(
                    "payment_invalid", $"A whole amount above 0, cash or card, a note of at most {CustomerPayments.MaxNoteLength} characters.");
            case CustomerPaymentError.ExceedsDebt:
                return CookProblems.Conflict("payment_exceeds_debt", "More than the customer owes.", ("maxAmount", result.MaxAmount));
            case CustomerPaymentError.RequestIdInUse:
                return CookProblems.Conflict("request_id_in_use", "This request id belongs to another payment.");
            case CustomerPaymentError.AlreadyRecorded:
                return CookProblems.Conflict(
                    "payment_already_recorded", "This request already recorded a payment of another amount or method.", ("amount", result.Payment!.Amount));
        }

        var debt = await CustomerDebt.ComputeAsync(db, id, cancellationToken);
        var body = new PaymentRecordedResponse(
            result.Payment!.Id,
            result.Payment.Amount,
            result.Payment.Method,
            result.Allocations.Select(line => new AllocationView(line.OrderId, line.MenuDate, line.Amount, line.Settles, line.Remaining)).ToList(),
            debt.Total);
        return result.Created
            ? TypedResults.Created($"/api/cook/customers/{id}/debt", body)
            : TypedResults.Ok(body);
    }
}
