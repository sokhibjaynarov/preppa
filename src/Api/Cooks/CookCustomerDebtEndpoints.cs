using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Addresses;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Debts;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.Outbox;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Cooks;

/// <summary>A row of "Mijozlar va qarzlar": the customer as <see cref="CookCustomerResponse"/>, plus the debt (<see cref="CustomerDebt"/>).</summary>
/// <param name="Phone">Masked for a support admin acting as the cook (<see cref="CookViewer.Phone"/>).</param>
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
/// <param name="Phone">Masked for a support admin acting as the cook (<see cref="CookViewer.Phone"/>).</param>
/// <param name="Addresses">The customer's active personal addresses (<see cref="AddressView.ForCook"/>: hidden from an admin).</param>
/// <param name="DebtRemindersEnabled">False: the customer turned the weekly debt reminder off ("Haftalik eslatmani o'chirgan").</param>
public sealed record CustomerDebtDetail(
    long Id,
    string FirstName,
    string? Phone,
    bool ManagedByCook,
    bool CanMessage,
    bool DebtRemindersEnabled,
    long? CreditLimit,
    long Debt,
    long LedgerBalance,
    long OpenCreditOrders,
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

/// <param name="Text">The statement as the customer would get it, for copying (a phone customer has no Telegram).</param>
/// <param name="CanMessage">"Botda yuborish" is possible.</param>
public sealed record DebtStatementResponse(string Text, long Debt, bool CanMessage);

public sealed record SendStatementRequest(Guid ClientRequestId);

/// <param name="Repeated">This request id was sent before: nothing new went out.</param>
public sealed record DebtStatementSent(string Text, bool Repeated);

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
        group.MapGet("{id:long}/statement", StatementAsync);
        group.MapPost("{id:long}/statement", SendStatementAsync).RequireRateLimiting(RateLimits.Orders);
        return endpoints;
    }

    /// <summary>The list rows, every customer's debt in one go (<see cref="CustomerDebt.ComputeManyAsync"/>).</summary>
    internal static async Task<List<CookCustomerListItem>> ListAsync(
        OshpazimDbContext db, IQueryable<CookCustomer> customers, bool byDebt, bool debtOnly, CookViewer viewer, CancellationToken cancellationToken)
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
                row.Id, row.UserId, row.FirstName, viewer.Phone(row.Phone), row.DefaultAddressId, row.TelegramUserId == null,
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

    internal static async Task<CustomerDebtDetail?> LoadAsync(OshpazimDbContext db, long id, CookViewer viewer, CancellationToken cancellationToken)
    {
        var customer = await db.CookCustomers.AsNoTracking().Where(row => row.Id == id)
            .Select(row => new
            {
                row.Id, row.User.FirstName, row.User.Phone, row.User.TelegramUserId, row.CanMessage, row.DebtRemindersEnabled, row.CreditLimit,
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
        // A courier's pending cash (step 13) is not a payment until the cook confirms it.
        var payments = await db.Payments.AsNoTracking().Where(payment => payment.CookCustomerId == id && payment.Status == PaymentStatus.Confirmed)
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
            customer.Id, customer.FirstName, viewer.Phone(customer.Phone), customer.TelegramUserId == null, canMessage,
            customer.DebtRemindersEnabled, customer.CreditLimit,
            debt.Total, debt.LedgerBalance, debt.OpenCreditOrders,
            unpaid.Select(order => new UnpaidOrderView(order.OrderId, order.MenuId, order.MenuDate, order.Total, order.Paid, order.Remaining)).ToList(),
            open, payments, addresses.Select(address => AddressView.ForCook(address, viewer)).ToList());
    }

    internal static Task<bool> HasActiveBotAsync(OshpazimDbContext db, CancellationToken cancellationToken) =>
        db.CookBots.AnyAsync(bot => bot.Status == CookBotStatus.Active, cancellationToken);

    private static async Task<Results<Ok<CustomerDebtDetail>, NotFound>> DetailAsync(
        long id, OshpazimDbContext db, CookViewer viewer, CancellationToken cancellationToken) =>
        await LoadAsync(db, id, viewer, cancellationToken) is { } detail ? TypedResults.Ok(detail) : TypedResults.NotFound();

    /// <summary>The credit limit (decision 15): 0 – 100 000 000 or none; money-related, so audited.</summary>
    private static async Task<Results<Ok<CustomerDebtDetail>, NotFound, ProblemHttpResult>> SetCreditLimitAsync(
        long id, CreditLimitRequest request, HttpContext http, OshpazimDbContext db, TimeProvider time, CookViewer viewer,
        CancellationToken cancellationToken)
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
            var actor = http.GetAuditActor();
            db.AuditLog.Add(new AuditLogEntry
            {
                ActorType = actor.Type,
                ActorUserId = actor.UserId,
                ImpersonatingCookId = actor.ImpersonatingCookId,
                Reason = actor.Reason,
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

        return TypedResults.Ok((await LoadAsync(db, id, viewer, cancellationToken))!);
    }

    private static async Task<Results<Created<PaymentRecordedResponse>, Ok<PaymentRecordedResponse>, NotFound, ProblemHttpResult>> RecordPaymentAsync(
        long id, RecordPaymentRequest request, HttpContext http, OshpazimDbContext db, CustomerPayments payments, CancellationToken cancellationToken)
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

    private static async Task<Results<Ok<DebtStatementResponse>, NotFound>> StatementAsync(
        long id, OshpazimDbContext db, DebtMessages messages, CancellationToken cancellationToken)
    {
        if (await StatementTextAsync(db, messages, id, cancellationToken) is not { } statement)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(new DebtStatementResponse(statement.Text, statement.Debt, statement.ChatId is not null));
    }

    /// <summary>
    /// "Botda yuborish": queued in the transaction that inserts <c>debt_notices (statement, clientRequestId)</c>, so a
    /// repeated request (a retry, a double tap) sends nothing more.
    /// </summary>
    private static async Task<Results<Ok<DebtStatementSent>, NotFound, ProblemHttpResult>> SendStatementAsync(
        long id, SendStatementRequest request, OshpazimDbContext db, DebtMessages messages, BotOutbox outbox, AfterCommit afterCommit,
        TimeProvider time, CancellationToken cancellationToken)
    {
        if (request.ClientRequestId == Guid.Empty)
        {
            return CookProblems.BadRequest("statement_invalid", "A request id is required.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var cookId = await db.CookCustomers.Where(row => row.Id == id).Select(row => (long?)row.CookId).SingleOrDefaultAsync(cancellationToken);
        if (cookId is not long tenantCookId)
        {
            return TypedResults.NotFound();
        }

        await CustomerLock.TakeAsync(db, id, cancellationToken);
        var statement = (await StatementTextAsync(db, messages, id, cancellationToken))!.Value;
        var key = request.ClientRequestId.ToString("D");
        var repeated = await db.DebtNotices.AnyAsync(
            notice => notice.CookCustomerId == id && notice.Kind == DebtNoticeKind.Statement && notice.NoticeKey == key, cancellationToken);
        if (repeated)
        {
            return TypedResults.Ok(new DebtStatementSent(statement.Text, Repeated: true));
        }

        if (statement.ChatId is not long chatId || statement.BotId is not long botId)
        {
            return CookProblems.Conflict("customer_cannot_be_messaged", "The cook's bot cannot write to this customer.");
        }

        if (statement.Debt <= 0)
        {
            return CookProblems.Conflict("customer_has_no_debt", "The customer owes nothing.");
        }

        if (!await DebtMessages.ClaimAsync(db, tenantCookId, id, DebtNoticeKind.Statement, key, time.GetUtcNow(), cancellationToken))
        {
            return TypedResults.Ok(new DebtStatementSent(statement.Text, Repeated: true));
        }

        outbox.Send(botId, chatId, statement.Text);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        afterCommit.Run();
        return TypedResults.Ok(new DebtStatementSent(statement.Text, Repeated: false));
    }

    /// <summary>The statement in the customer's language; <c>ChatId</c>/<c>BotId</c> only when the bot may write to them.</summary>
    private static async Task<(string Text, long Debt, long? ChatId, long? BotId)?> StatementTextAsync(
        OshpazimDbContext db, DebtMessages messages, long id, CancellationToken cancellationToken)
    {
        var customer = await db.CookCustomers.AsNoTracking().Where(row => row.Id == id)
            .Select(row => new
            {
                row.CookId, row.CanMessage, row.User.TelegramUserId, row.User.Language, Deleted = row.User.DeletedAt != null,
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (customer is null)
        {
            return null;
        }

        var cook = await db.Cooks.AsNoTracking().Where(row => row.Id == customer.CookId)
            .Select(row => new { row.DisplayName, row.PaymentDetails }).SingleAsync(cancellationToken);
        var debt = await CustomerDebt.ComputeAsync(db, id, exceptOrderId: null, cancellationToken);
        var lines = await DebtMessages.LinesAsync(db, id, cancellationToken);
        var text = await messages.StatementAsync(
            customer.CookId, cook.DisplayName, cook.PaymentDetails, debt.Total, lines, customer.Language, cancellationToken);
        var botId = await db.CookBots.AsNoTracking().Where(bot => bot.Status == CookBotStatus.Active)
            .Select(bot => (long?)bot.BotId).FirstOrDefaultAsync(cancellationToken);
        var reachable = customer.CanMessage && customer.TelegramUserId != null && !customer.Deleted && botId != null;
        return (text, debt.Total, reachable ? customer.TelegramUserId : null, reachable ? botId : null);
    }
}
