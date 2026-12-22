using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Finance;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;
using Wlcm;
using Wlcm.Orders;

namespace Preppa.Api.Billing.Online;

/// <summary>What a pay tap ends in.</summary>
public abstract record PayLinkResult
{
    public sealed record Redirect(Uri Url) : PayLinkResult;

    public sealed record InvoicePaid : PayLinkResult;

    public sealed record InvoiceCancelled : PayLinkResult;

    /// <summary>Another tap is creating the order right now.</summary>
    public sealed record Wait : PayLinkResult;

    /// <summary>WLCM did not answer as it should; the cook can tap again or pay by card.</summary>
    public sealed record Unavailable : PayLinkResult;

    public sealed record NotFound : PayLinkResult;
}

/// <summary>
/// The invoice's WLCM order behind a pay tap (step 19c): one live order per invoice (<c>creating</c> or <c>open</c>,
/// <c>ux_invoice_payment_orders_live</c>), created on the first tap and shared by every app. No transaction is open
/// during a WLCM call; the create and the writes after it run with <see cref="CancellationToken.None"/>, so a closed
/// browser never leaves an order WLCM made without its id here. External ids are <c>{prefix}-inv-{id}</c>, then
/// <c>-r{attempt}</c> for every new attempt (WLCM keeps an external id forever).
/// </summary>
public sealed partial class InvoicePaymentOrders(
    PreppaDbContext db,
    OnlineBilling billing,
    OnlinePayments payments,
    PlatformBot platform,
    TimeProvider time,
    ILogger<InvoicePaymentOrders> logger,
    IWlcmClient? wlcm = null)
{
    /// <summary>Attempts one tap may start in a row after WLCM answered 409 (the external id was taken).</summary>
    public const int MaxConflictAttempts = 5;

    /// <summary>A <c>creating</c> row older than this lost its process: it becomes <c>unknown</c> (client timeout is 30 s).</summary>
    public static readonly TimeSpan StaleCreating = TimeSpan.FromMinutes(2);

    private const string TelegramUrl = "https://t.me/";

    /// <summary>How long a tap waits for Telegram to tell the platform bot's username (known after the first answer).</summary>
    private static readonly TimeSpan UsernameWait = TimeSpan.FromSeconds(3);

    private const int CreatingPolls = 5;

    private static readonly TimeSpan CreatingPollInterval = TimeSpan.FromSeconds(1);

    /// <summary>The language of the invoice's cook owner (the page language); Uzbek without one.</summary>
    public async Task<Language> LanguageAsync(long invoiceId, CancellationToken cancellationToken) =>
        await (
                from invoice in db.Invoices.IgnoreQueryFilters([TenantFilter.Name])
                join cook in db.Cooks.IgnoreQueryFilters([TenantFilter.Name]) on invoice.CookId equals cook.Id
                join user in db.Users.IgnoreQueryFilters([TenantFilter.Name]) on cook.OwnerUserId equals user.Id
                where invoice.Id == invoiceId
                select (Language?)user.Language)
            .SingleOrDefaultAsync(cancellationToken) ?? Language.Uz;

    public async Task<PayLinkResult> LinkAsync(long invoiceId, InvoicePaymentMethod provider, CancellationToken requestAborted)
    {
        if (wlcm is null)
        {
            return new PayLinkResult.NotFound();
        }

        var invoice = await InvoiceAsync(invoiceId, requestAborted);
        if (invoice is null || !billing.IsEnabledFor(invoice.CookId))
        {
            return new PayLinkResult.NotFound();
        }

        if (Closed(invoice) is { } closed)
        {
            return closed;
        }

        if (invoice.Amount <= 0)
        {
            return new PayLinkResult.Unavailable();
        }

        // Before anything is written: it may have to ask Telegram.
        var returnUrl = await ReturnUrlAsync(requestAborted);
        var obtained = await ObtainAsync(invoice, provider, returnUrl, requestAborted);
        if (obtained.Result is { } result)
        {
            return result;
        }

        var order = obtained.Order!;

        // The owner may have closed the invoice by hand meanwhile: no checkout for a closed invoice.
        invoice = (await InvoiceAsync(invoiceId, CancellationToken.None))!;
        if (Closed(invoice) is { } closedNow)
        {
            return closedNow;
        }

        await Rows().Where(row => row.Id == order.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.LastProvider, provider), CancellationToken.None);

        try
        {
            var link = await wlcm.Orders.GenerateLinkAsync(order.WlcmOrderId!.Value, OnlineProviders.ToWlcm(provider), returnUrl, requestAborted);
            return new PayLinkResult.Redirect(link.CheckoutUrl);
        }
        catch (Exception exception) when (exception is WlcmApiException or HttpRequestException or TaskCanceledException
                                          && !requestAborted.IsCancellationRequested)
        {
            LogLinkFailed(logger, invoiceId, OnlineProviders.Name(provider), exception.GetType().Name, StatusOf(exception));
        }

        return await AfterLinkFailedAsync(invoiceId, order);
    }

    /// <summary>A link WLCM refused: the order may be paid (write it), cancelled or unknown to WLCM (the next tap makes a new one).</summary>
    private async Task<PayLinkResult> AfterLinkFailedAsync(long invoiceId, InvoicePaymentOrder order)
    {
        WlcmOrderInfo status;
        try
        {
            status = await wlcm!.Orders.GetStatusAsync(order.WlcmOrderId!.Value, CancellationToken.None);
        }
        catch (Exception exception) when (exception is WlcmApiException or HttpRequestException or TaskCanceledException)
        {
            LogStatusFailed(logger, invoiceId, exception.GetType().Name, StatusOf(exception));
            if (exception is WlcmApiException { StatusCode: HttpStatusCode.NotFound })
            {
                await payments.NotKnownToWlcmAsync(order.Id, CancellationToken.None);
            }

            return new PayLinkResult.Unavailable();
        }

        await payments.ApplyAsync(order.Id, null, status, CancellationToken.None);
        var invoice = (await InvoiceAsync(invoiceId, CancellationToken.None))!;
        return Closed(invoice) ?? new PayLinkResult.Unavailable();
    }

    private sealed record Obtained(InvoicePaymentOrder? Order, PayLinkResult? Result);

    /// <summary>The live open order, created here when there is none.</summary>
    private async Task<Obtained> ObtainAsync(Invoice invoice, InvoicePaymentMethod provider, Uri returnUrl, CancellationToken requestAborted)
    {
        var conflicts = 0;
        while (true)
        {
            var live = await LiveAsync(invoice.Id, CancellationToken.None);
            if (live is { Status: InvoicePaymentOrderStatus.Open, WlcmOrderId: not null })
            {
                return new(live, null);
            }

            if (live is { Status: InvoicePaymentOrderStatus.Creating })
            {
                if (live.CreatedAt > time.GetUtcNow() - StaleCreating)
                {
                    // Another tap is creating it: wait for it a few seconds.
                    for (var poll = 0; poll < CreatingPolls; poll++)
                    {
                        await Task.Delay(CreatingPollInterval, requestAborted);
                        var now = await Rows().AsNoTracking().SingleAsync(row => row.Id == live.Id, requestAborted);
                        if (now is { Status: InvoicePaymentOrderStatus.Open, WlcmOrderId: not null })
                        {
                            return new(now, null);
                        }

                        if (now.Status != InvoicePaymentOrderStatus.Creating)
                        {
                            break;
                        }
                    }

                    if (await LiveAsync(invoice.Id, CancellationToken.None) is { Status: InvoicePaymentOrderStatus.Creating })
                    {
                        return new(null, new PayLinkResult.Wait());
                    }

                    continue;
                }

                await MoveAsync(live.Id, InvoicePaymentOrderStatus.Creating, InvoicePaymentOrderStatus.Unknown);
                continue;
            }

            var rowId = await InsertAsync(invoice, provider);
            if (rowId is null)
            {
                // Not pending any more, or a parallel tap inserted first.
                var current = (await InvoiceAsync(invoice.Id, CancellationToken.None))!;
                if (Closed(current) is { } closed)
                {
                    return new(null, closed);
                }

                continue;
            }

            var created = await CreateAsync(invoice, rowId.Value, returnUrl);
            switch (created)
            {
                case CreateOutcome.Open:
                    return new(await Rows().AsNoTracking().SingleAsync(row => row.Id == rowId, CancellationToken.None), null);
                case CreateOutcome.Conflict when ++conflicts < MaxConflictAttempts:
                    continue;
                case CreateOutcome.Wait:
                    return new(null, new PayLinkResult.Wait());
                default:
                    return new(null, new PayLinkResult.Unavailable());
            }
        }
    }

    private enum CreateOutcome
    {
        Open,
        Conflict,
        Wait,
        Failed,
    }

    /// <summary>Creates the WLCM order of a row this tap inserted (<c>creating</c>) and records the outcome.</summary>
    private async Task<CreateOutcome> CreateAsync(Invoice invoice, long rowId, Uri returnUrl)
    {
        var row = await Rows().AsNoTracking().SingleAsync(entry => entry.Id == rowId, CancellationToken.None);
        WlcmOrder order;
        try
        {
            order = await wlcm!.Orders.CreateAsync(
                new CreateOrderRequest(
                    row.ExternalId, UzsAmount.FromSom(row.Amount), returnUrl, "Preppa obunasi " + BillingMessages.Period(invoice)),
                CancellationToken.None);
        }
        catch (WlcmApiException exception) when (exception.StatusCode == HttpStatusCode.Conflict && !exception.OutcomeUnknown)
        {
            LogCreateFailed(logger, invoice.Id, row.Attempt, nameof(WlcmApiException), 409);
            await MoveAsync(rowId, InvoicePaymentOrderStatus.Creating, InvoicePaymentOrderStatus.Unknown);
            return CreateOutcome.Conflict;
        }
        catch (Exception exception) when (exception is WlcmApiException { OutcomeUnknown: true } or HttpRequestException or OperationCanceledException)
        {
            // The order may exist at WLCM, but nobody has its link: the next tap starts a new attempt.
            LogCreateFailed(logger, invoice.Id, row.Attempt, exception.GetType().Name, StatusOf(exception));
            await MoveAsync(rowId, InvoicePaymentOrderStatus.Creating, InvoicePaymentOrderStatus.Unknown);
            return CreateOutcome.Failed;
        }
        catch (WlcmApiException exception)
        {
            LogCreateFailed(logger, invoice.Id, row.Attempt, exception.GetType().Name, StatusOf(exception));
            await MoveAsync(rowId, InvoicePaymentOrderStatus.Creating, InvoicePaymentOrderStatus.Failed);
            return CreateOutcome.Failed;
        }

        var now = time.GetUtcNow();
        var opened = await Rows().Where(entry => entry.Id == rowId && entry.Status == InvoicePaymentOrderStatus.Creating)
            .ExecuteUpdateAsync(
                set => set.SetProperty(entry => entry.WlcmOrderId, order.OrderId)
                    .SetProperty(entry => entry.Status, InvoicePaymentOrderStatus.Open)
                    .SetProperty(entry => entry.UpdatedAt, now),
                CancellationToken.None);
        if (opened == 1)
        {
            return CreateOutcome.Open;
        }

        // Moved meanwhile (a stale-row cleanup): keep WLCM's id so the webhook still knows the order, but send no one there.
        await Rows().Where(entry => entry.Id == rowId)
            .ExecuteUpdateAsync(
                set => set.SetProperty(entry => entry.WlcmOrderId, order.OrderId).SetProperty(entry => entry.UpdatedAt, now),
                CancellationToken.None);
        return CreateOutcome.Wait;
    }

    /// <summary>
    /// Inserts the next attempt's <c>creating</c> row while the invoice is pending; null when it is not pending or a live
    /// row exists (<c>ON CONFLICT DO NOTHING</c>). One statement, no transaction around it.
    /// </summary>
    private async Task<long?> InsertAsync(Invoice invoice, InvoicePaymentMethod provider)
    {
        var prefix = billing.OrderPrefix + "-inv-";
        var providerName = OnlineProviders.Name(provider);
        var now = time.GetUtcNow();
        var inserted = await db.Database.SqlQuery<long>($"""
            WITH next AS (
                SELECT COALESCE(MAX(attempt) + 1, 0) AS n
                FROM invoice_payment_orders
                WHERE invoice_id = {invoice.Id} AND cook_id = {invoice.CookId}
            )
            INSERT INTO invoice_payment_orders (cook_id, invoice_id, attempt, external_id, amount, status, last_provider, created_at, updated_at)
            SELECT i.cook_id, i.id, next.n,
                   {prefix} || i.id::text || CASE WHEN next.n > 0 THEN '-r' || next.n::text ELSE '' END,
                   i.amount, 'creating', {providerName}, {now}, {now}
            FROM invoices i CROSS JOIN next
            WHERE i.id = {invoice.Id} AND i.cook_id = {invoice.CookId} AND i.status = 'pending'
            ON CONFLICT DO NOTHING
            RETURNING id AS "Value"
            """).ToListAsync(CancellationToken.None);
        return inserted.Count == 0 ? null : inserted[0];
    }

    private Task<int> MoveAsync(long rowId, InvoicePaymentOrderStatus from, InvoicePaymentOrderStatus to)
    {
        var now = time.GetUtcNow();
        return Rows().Where(row => row.Id == rowId && row.Status == from)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, to).SetProperty(row => row.UpdatedAt, now), CancellationToken.None);
    }

    private Task<InvoicePaymentOrder?> LiveAsync(long invoiceId, CancellationToken cancellationToken) =>
        Rows().AsNoTracking()
            .Where(row => row.InvoiceId == invoiceId
                && (row.Status == InvoicePaymentOrderStatus.Creating || row.Status == InvoicePaymentOrderStatus.Open))
            .SingleOrDefaultAsync(cancellationToken);

    private Task<Invoice?> InvoiceAsync(long invoiceId, CancellationToken cancellationToken) =>
        db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleOrDefaultAsync(invoice => invoice.Id == invoiceId, cancellationToken);

    private IQueryable<InvoicePaymentOrder> Rows() => db.InvoicePaymentOrders.IgnoreQueryFilters([TenantFilter.Name]);

    /// <summary>
    /// Where the app sends the payer back to: the platform bot. WLCM wants an address in every call, but a payment does not
    /// need the bot: when its username is not known yet (the API has just started) and Telegram does not answer, it is
    /// Telegram without the bot.
    /// </summary>
    private async Task<Uri> ReturnUrlAsync(CancellationToken requestAborted)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
        wait.CancelAfter(UsernameWait);
        try
        {
            return new(TelegramUrl + await platform.GetUsernameAsync(wait.Token));
        }
        catch (Exception exception) when (exception is BotCallFailedException or OperationCanceledException
                                          && !requestAborted.IsCancellationRequested)
        {
            LogUsernameUnknown(logger, exception.GetType().Name);
            return new(TelegramUrl);
        }
    }

    private static PayLinkResult? Closed(Invoice invoice) => invoice.Status switch
    {
        InvoiceStatus.Paid => new PayLinkResult.InvoicePaid(),
        InvoiceStatus.Cancelled => new PayLinkResult.InvoiceCancelled(),
        _ => null,
    };

    private static int? StatusOf(Exception exception) => exception is WlcmApiException { StatusCode: { } code } ? (int)code : null;

    [LoggerMessage(Level = LogLevel.Warning, Message = "WLCM order create failed for invoice {InvoiceId} attempt {Attempt}: {ErrorType} {StatusCode}")]
    private static partial void LogCreateFailed(ILogger logger, long invoiceId, int attempt, string errorType, int? statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Platform bot username not known ({ErrorType}): the payment's return link is without the bot")]
    private static partial void LogUsernameUnknown(ILogger logger, string errorType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "WLCM payment link failed for invoice {InvoiceId} via {Provider}: {ErrorType} {StatusCode}")]
    private static partial void LogLinkFailed(ILogger logger, long invoiceId, string provider, string errorType, int? statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "WLCM order status failed for invoice {InvoiceId}: {ErrorType} {StatusCode}")]
    private static partial void LogStatusFailed(ILogger logger, long invoiceId, string errorType, int? statusCode);
}
