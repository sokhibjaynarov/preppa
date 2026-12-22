using Microsoft.EntityFrameworkCore;
using Preppa.Api.Telegram;
using Preppa.Domain.Finance;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Wlcm;
using Wlcm.Orders;

namespace Preppa.Api.Billing.Online;

public enum OnlinePaymentOutcome
{
    /// <summary>The invoice is paid now.</summary>
    Paid,

    /// <summary>This payment was written before; nothing changed.</summary>
    Duplicate,

    /// <summary>A payment that cannot go on the invoice; the owners were told once.</summary>
    Unapplied,

    /// <summary>The order was cancelled at WLCM before any payment.</summary>
    Cancelled,

    /// <summary>A paid order was refunded; the owners were told once, the invoice stays paid.</summary>
    RefundAlerted,

    /// <summary>Not paid yet, or nothing to change.</summary>
    Ignored,
}

/// <summary>
/// Writes a WLCM order status onto its invoice (step 19c): the one place for the webhook, the reconcile job and /pay.
/// The status must come from <c>GetStatusAsync</c> (never from the webhook body alone). A payment is state 2 and not
/// cancelled; it goes on the invoice only with the exact amount, on a pending invoice, as the order's first payment, of a
/// cook the apps are on for (<see cref="OnlineBilling.IsEnabledFor"/>), through <see cref="InvoiceActions.ApplyPaidAsync"/>.
/// Every other payment leaves the invoice alone and alerts the owners once (<see cref="OnlinePaymentAlerts"/>). One short
/// transaction: cook <c>FOR UPDATE</c> (as every billing writer), then the order row <c>FOR UPDATE</c>; no network call inside.
/// </summary>
public sealed partial class OnlinePayments(
    PreppaDbContext db,
    OnlineBilling billing,
    InvoiceActions actions,
    OnlinePaymentAlerts alerts,
    AfterCommit afterCommit,
    TimeProvider time,
    ILogger<OnlinePayments> logger)
{
    /// <param name="eventPaymentId">The payment a paid webhook event names; null for every other event, the job and /pay.</param>
    public async Task<OnlinePaymentOutcome> ApplyAsync(long orderRowId, long? eventPaymentId, WlcmOrderInfo status, CancellationToken cancellationToken)
    {
        var cookId = await Rows().Where(row => row.Id == orderRowId).Select(row => (long?)row.CookId).SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException($"WLCM order row {orderRowId} does not exist.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT id FROM cooks WHERE id = {cookId} FOR UPDATE", cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT id FROM invoice_payment_orders WHERE id = {orderRowId} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        var order = await Rows().AsNoTracking().SingleAsync(row => row.Id == orderRowId, cancellationToken);
        var invoice = await db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(entry => entry.Id == order.InvoiceId, cancellationToken);

        // A paid event's signed payment id first: after a second payment the status may still report the first one (design §13).
        var outcome = await DecideAsync(order, invoice, eventPaymentId ?? status.PaymentId, status, cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        afterCommit.Run();
        return outcome;
    }

    /// <summary>
    /// WLCM answered 404 for the status of an open order (/pay and the reconcile job): it was made with other keys and
    /// nobody can pay it here. The row becomes <c>unknown</c>, so the next tap makes a new order; it keeps WLCM's id, so a
    /// payment that still comes for it finds its invoice.
    /// </summary>
    public async Task NotKnownToWlcmAsync(long orderRowId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var moved = await Rows().Where(row => row.Id == orderRowId && row.Status == InvoicePaymentOrderStatus.Open)
            .ExecuteUpdateAsync(
                set => set.SetProperty(row => row.Status, InvoicePaymentOrderStatus.Unknown).SetProperty(row => row.UpdatedAt, now),
                cancellationToken);
        if (moved == 1)
        {
            LogNotKnownToWlcm(logger, orderRowId);
        }
    }

    private async Task<OnlinePaymentOutcome> DecideAsync(
        InvoicePaymentOrder order, Invoice invoice, long? paymentId, WlcmOrderInfo status, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var provider = OnlineProviders.FromGateway(status.Gateway) ?? order.LastProvider ?? InvoicePaymentMethod.Click;
        var settled = order.Status is InvoicePaymentOrderStatus.Paid or InvoicePaymentOrderStatus.Unapplied;

        if (status.State is WlcmPaymentState.CancelledBeforePayment or WlcmPaymentState.CancelledAfterPayment || status.IsCancelled)
        {
            if (order.Status == InvoicePaymentOrderStatus.Paid)
            {
                await alerts.RefundedAsync(await CookNameAsync(order.CookId, cancellationToken), invoice, order.Provider ?? provider,
                    UzsAmount.FromSom(order.Amount), order.WlcmOrderId!.Value, cancellationToken);
                return OnlinePaymentOutcome.RefundAlerted;
            }

            if (settled || order.Status == InvoicePaymentOrderStatus.Cancelled)
            {
                return OnlinePaymentOutcome.Ignored;
            }

            await UpdateAsync(order.Id, InvoicePaymentOrderStatus.Cancelled, null, null, null, now, cancellationToken);
            return OnlinePaymentOutcome.Cancelled;
        }

        if (status.State != WlcmPaymentState.Success)
        {
            return OnlinePaymentOutcome.Ignored;
        }

        if (settled && order.PaymentId == paymentId)
        {
            return OnlinePaymentOutcome.Duplicate;
        }

        var appsOn = billing.IsEnabledFor(order.CookId);
        var exactAmount = status.Amount == UzsAmount.FromSom(order.Amount);
        if (appsOn && !settled && exactAmount && invoice.Status == InvoiceStatus.Pending)
        {
            var paid = await actions.ApplyPaidAsync(
                invoice, provider, Domain.Platform.AuditActorType.System, null, "invoice.paid_online",
                new Dictionary<string, object?>
                {
                    ["wlcm_order_id"] = order.WlcmOrderId,
                    ["payment_id"] = paymentId,
                    ["provider"] = OnlineProviders.Name(provider),
                },
                cancellationToken);
            if (paid is not null)
            {
                await UpdateAsync(order.Id, InvoicePaymentOrderStatus.Paid, provider, paymentId, now, now, cancellationToken);
                return OnlinePaymentOutcome.Paid;
            }

            // Not pending after all: read it again for the reason (the cook lock makes this unreachable today).
            invoice = await db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(entry => entry.Id == invoice.Id, cancellationToken);
        }

        var paidOnline = invoice.Status == InvoiceStatus.Paid && await Rows()
            .AnyAsync(row => row.InvoiceId == invoice.Id && row.Status == InvoicePaymentOrderStatus.Paid, cancellationToken);
        var reason = !appsOn ? UnappliedReason.Sandbox
            : settled ? UnappliedReason.SecondPayment
            : paidOnline ? UnappliedReason.InvoicePaidOnline
            : invoice.Status == InvoiceStatus.Paid ? UnappliedReason.InvoicePaid
            : invoice.Status == InvoiceStatus.Cancelled ? UnappliedReason.InvoiceCancelled
            : UnappliedReason.AmountMismatch;
        if (!settled)
        {
            await UpdateAsync(order.Id, InvoicePaymentOrderStatus.Unapplied, provider, paymentId, null, now, cancellationToken);
        }

        await alerts.UnappliedAsync(
            await CookNameAsync(order.CookId, cancellationToken), invoice, provider, status.Amount, order.Amount, paymentId,
            order.WlcmOrderId!.Value, reason, cancellationToken);
        return OnlinePaymentOutcome.Unapplied;
    }

    private IQueryable<InvoicePaymentOrder> Rows() => db.InvoicePaymentOrders.IgnoreQueryFilters([TenantFilter.Name]);

    private Task<int> UpdateAsync(
        long id,
        InvoicePaymentOrderStatus status,
        InvoicePaymentMethod? provider,
        long? paymentId,
        DateTimeOffset? paidAt,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        provider is null
            ? Rows().Where(row => row.Id == id).ExecuteUpdateAsync(
                set => set.SetProperty(row => row.Status, status).SetProperty(row => row.UpdatedAt, now), cancellationToken)
            : Rows().Where(row => row.Id == id).ExecuteUpdateAsync(
                set => set.SetProperty(row => row.Status, status)
                    .SetProperty(row => row.Provider, provider)
                    .SetProperty(row => row.PaymentId, paymentId)
                    .SetProperty(row => row.PaidAt, paidAt)
                    .SetProperty(row => row.UpdatedAt, now),
                cancellationToken);

    private Task<string> CookNameAsync(long cookId, CancellationToken cancellationToken) =>
        db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(cook => cook.Id == cookId).Select(cook => cook.DisplayName).SingleAsync(cancellationToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "WLCM does not know the order of row {OrderRowId} (404): the next tap makes a new one")]
    private static partial void LogNotKnownToWlcm(ILogger logger, long orderRowId);
}
