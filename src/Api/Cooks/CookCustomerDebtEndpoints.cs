using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Addresses;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Cooks;

/// <summary>A row of "Mijozlar va qarzlar": the customer as <see cref="CookCustomerResponse"/>, plus the debt (<see cref="CustomerDebt"/>).</summary>
/// <param name="Debt">What the customer owes (the customer's own "Qarzim" shows the same number).</param>
/// <param name="CanMessage">The cook's bot may write to them (Telegram customer who allowed it).</param>
public sealed record CookCustomerListItem(
    long Id, long UserId, string FirstName, string? Phone, long? AddressId, bool ManagedByCook,
    long Debt, long LedgerBalance, long OpenCreditOrders, long? CreditLimit, bool CanMessage);

/// <param name="Paid">Paid on it so far (from the ledger); <paramref name="Remaining"/> is what is left.</param>
public sealed record UnpaidOrderView(long OrderId, long MenuId, DateOnly MenuDate, long Total, long Paid, long Remaining);

/// <summary>A credit order whose menu has not closed yet: part of the debt, not payable until the close.</summary>
public sealed record OpenCreditOrderView(long OrderId, long MenuId, DateOnly MenuDate, long Total);

public sealed record PaymentView(long Id, long Amount, PaymentMethod Method, string? Note, DateTimeOffset CreatedAt);

/// <summary>The customer card (SPEC "Oshpaz paneli" 8, step 10).</summary>
/// <param name="Credit">Paid ahead (a paid order cancelled or made smaller): shown as "Ortiqcha to'langan"; returning it is outside the system.</param>
public sealed record CustomerDebtDetail(
    long Id,
    string FirstName,
    string? Phone,
    bool ManagedByCook,
    bool CanMessage,
    long? CreditLimit,
    long Debt,
    long LedgerBalance,
    long OpenCreditOrders,
    long Credit,
    List<UnpaidOrderView> UnpaidOrders,
    List<OpenCreditOrderView> OpenOrders,
    List<PaymentView> Payments,
    List<PersonalAddressResponse> Addresses);

/// <param name="Amount">Whole so'm; a fraction, exponent or string is refused by the JSON reader (400).</param>
public sealed record RecordPaymentRequest(
    Guid ClientRequestId,
    [property: JsonNumberHandling(JsonNumberHandling.Strict)] long Amount,
    PaymentMethod Method,
    string? Note);

public sealed record AllocationView(long OrderId, DateOnly MenuDate, long Amount, bool Settles, long Remaining);

/// <param name="Debt">The customer's debt after the payment.</param>
public sealed record PaymentRecordedResponse(long PaymentId, long Amount, PaymentMethod Method, List<AllocationView> Allocations, long Debt);

/// <param name="CreditLimit">0 – 100 000 000 so'm; null: no limit.</param>
public sealed record CreditLimitRequest(long? CreditLimit);

/// <summary>
/// "Mijozlar va qarzlar" (SPEC "Oshpaz paneli" 8, step 10): the customer card, payment by total amount (oldest orders
/// first, partial too: <see cref="CustomerPayments"/>) and the credit limit. Every number comes from
/// <see cref="CustomerDebt"/> and the ledger. Another cook's customer is a bare 404.
/// </summary>
public static class CookCustomerDebtEndpoints
{
    public const long MaxCreditLimit = 100_000_000;

    public const int PaymentHistory = 20;

    public static IEndpointRouteBuilder MapCookCustomerDebtEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook/customers").RequireCookTenant();
        group.MapGet("{id:long}/debt", DetailAsync);
        group.MapPatch("{id:long}", SetCreditLimitAsync).RequireRateLimiting(RateLimits.Orders);
        group.MapPost("{id:long}/payments", RecordPaymentAsync).RequireRateLimiting(RateLimits.Orders);
        return endpoints;
    }

    /// <summary>The list rows, every customer's debt in one go (<see cref="CustomerDebt.ComputeManyAsync"/>).</summary>
    internal static async Task<List<CookCustomerListItem>> ListAsync(
        OshpazimDbContext db, IQueryable<CookCustomer> customers, bool byDebt, bool debtOnly, CancellationToken cancellationToken)
    {
        var byName = !byDebt && !debtOnly;
        if (byName)
        {
            customers = customers.OrderBy(customer => customer.User.FirstName).ThenBy(customer => customer.Id).Take(200);
        }

        var debts = await CustomerDebt.ComputeManyAsync(db, cancellationToken);
        var hasBot = await HasActiveBotAsync(db, cancellationToken);
        var rows = await customers
            .Select(customer => new
            {
                customer.Id, customer.UserId, customer.User.FirstName, customer.User.Phone, customer.DefaultAddressId,
                customer.User.TelegramUserId, customer.CreditLimit, customer.CanMessage, Deleted = customer.User.DeletedAt != null,
            })
            .ToListAsync(cancellationToken);
        var items = rows.Select(row =>
        {
            var debt = debts.GetValueOrDefault(row.Id, CustomerDebt.None);
            return new CookCustomerListItem(
                row.Id, row.UserId, row.FirstName, row.Phone, row.DefaultAddressId, row.TelegramUserId == null,
                debt.Total, debt.LedgerBalance, debt.OpenCreditOrders, row.CreditLimit,
                hasBot && row.CanMessage && row.TelegramUserId != null && !row.Deleted);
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

    internal static async Task<CustomerDebtDetail?> LoadAsync(OshpazimDbContext db, long id, CancellationToken cancellationToken)
    {
        var customer = await db.CookCustomers.AsNoTracking().Where(row => row.Id == id)
            .Select(row => new
            {
                row.Id, row.User.FirstName, row.User.Phone, row.User.TelegramUserId, row.CanMessage, row.CreditLimit,
                Deleted = row.User.DeletedAt != null,
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (customer is null)
        {
            return null;
        }

        var debt = await CustomerDebt.ComputeAsync(db, id, exceptOrderId: null, cancellationToken);
        var unpaid = await CustomerPayments.UnpaidOrdersAsync(db, id, cancellationToken);
        var ledger = db.LedgerEntries;
        var open = await db.Orders.AsNoTracking()
            .Where(order => order.CookCustomerId == id && order.PaymentMethod == OrderPaymentMethod.Credit
                && order.Status != OrderStatus.Cancelled && order.Status != OrderStatus.Delivered
                && !ledger.Any(entry => entry.OrderId == order.Id))
            .Join(db.DailyMenus, order => order.MenuId, menu => menu.Id, (order, menu) => new { order.Id, MenuId = menu.Id, menu.Date, order.Total })
            .OrderBy(row => row.Date).ThenBy(row => row.Id)
            .Select(row => new OpenCreditOrderView(row.Id, row.MenuId, row.Date, row.Total))
            .ToListAsync(cancellationToken);
        var payments = await db.Payments.AsNoTracking().Where(payment => payment.CookCustomerId == id)
            .OrderByDescending(payment => payment.CreatedAt).ThenByDescending(payment => payment.Id)
            .Take(PaymentHistory)
            .Select(payment => new PaymentView(payment.Id, payment.Amount, payment.Method, payment.Note, payment.CreatedAt))
            .ToListAsync(cancellationToken);
        var addresses = await db.Addresses.AsNoTracking()
            .Where(address => address.Kind == AddressKind.Personal && address.CookCustomerId == id && address.Active)
            .OrderBy(address => address.Name).ThenBy(address => address.Id)
            .ToListAsync(cancellationToken);
        var canMessage = customer.CanMessage && customer.TelegramUserId != null && !customer.Deleted && await HasActiveBotAsync(db, cancellationToken);

        return new CustomerDebtDetail(
            customer.Id, customer.FirstName, customer.Phone, customer.TelegramUserId == null, canMessage, customer.CreditLimit,
            debt.Total, debt.LedgerBalance, debt.OpenCreditOrders, Math.Max(0, debt.LedgerBalance),
            unpaid.Select(order => new UnpaidOrderView(order.OrderId, order.MenuId, order.MenuDate, order.Total, order.Paid, order.Remaining)).ToList(),
            open, payments, addresses.Select(AddressView.ForCook).ToList());
    }

    internal static Task<bool> HasActiveBotAsync(OshpazimDbContext db, CancellationToken cancellationToken) =>
        db.CookBots.AnyAsync(bot => bot.Status == CookBotStatus.Active, cancellationToken);

    private static async Task<Results<Ok<CustomerDebtDetail>, NotFound>> DetailAsync(
        long id, OshpazimDbContext db, CancellationToken cancellationToken) =>
        await LoadAsync(db, id, cancellationToken) is { } detail ? TypedResults.Ok(detail) : TypedResults.NotFound();

    /// <summary>The credit limit (decision 15): 0 – 100 000 000 or none; money-related, so audited.</summary>
    private static async Task<Results<Ok<CustomerDebtDetail>, NotFound, ProblemHttpResult>> SetCreditLimitAsync(
        long id, CreditLimitRequest request, ClaimsPrincipal user, OshpazimDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        if (request.CreditLimit is < 0 or > MaxCreditLimit)
        {
            return CookProblems.BadRequest("credit_limit_invalid", $"0–{MaxCreditLimit} so'm, or empty for no limit.");
        }

        var customer = await db.CookCustomers.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (customer is null)
        {
            return TypedResults.NotFound();
        }

        if (customer.CreditLimit != request.CreditLimit)
        {
            db.AuditLog.Add(new AuditLogEntry
            {
                ActorType = AuditActorType.Cook,
                ActorUserId = user.GetUserId(),
                CookId = customer.CookId,
                Action = "credit_limit_changed",
                Entity = "cook_customer",
                EntityId = id.ToString(CultureInfo.InvariantCulture),
                Before = new JsonObject { ["credit_limit"] = customer.CreditLimit }.ToJsonString(),
                After = new JsonObject { ["credit_limit"] = request.CreditLimit }.ToJsonString(),
                CreatedAt = time.GetUtcNow(),
            });
            customer.CreditLimit = request.CreditLimit;
            await db.SaveChangesAsync(cancellationToken);
        }

        return TypedResults.Ok((await LoadAsync(db, id, cancellationToken))!);
    }

    private static async Task<Results<Created<PaymentRecordedResponse>, Ok<PaymentRecordedResponse>, NotFound, ProblemHttpResult>> RecordPaymentAsync(
        long id, RecordPaymentRequest request, ClaimsPrincipal user, OshpazimDbContext db, CustomerPayments payments, CancellationToken cancellationToken)
    {
        var result = await payments.RecordAsync(
            id, request.ClientRequestId, request.Amount, request.Method, request.Note, user.GetUserId(), cancellationToken);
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
        }

        var debt = await CustomerDebt.ComputeAsync(db, id, exceptOrderId: null, cancellationToken);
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
