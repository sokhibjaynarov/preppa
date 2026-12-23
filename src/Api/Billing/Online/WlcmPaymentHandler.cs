using Microsoft.EntityFrameworkCore;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Wlcm;
using Wlcm.AspNetCore;
using Wlcm.Orders;

namespace Preppa.Api.Billing.Online;

/// <summary>
/// WLCM's verified webhook events (step 19c; the package checked the signature). The event only says "look at this
/// order": its unsigned fields are not trusted, the order's status is read again from WLCM and written by
/// <see cref="OnlinePayments"/> (the same code as /pay and the reconcile job). A failing status read throws: the endpoint
/// answers 500 and WLCM retries. Its own short transaction, outside the Telegram webhook pipeline.
/// </summary>
public sealed partial class WlcmPaymentHandler(
    PreppaDbContext db,
    IWlcmClient wlcm,
    OnlineBilling billing,
    OnlinePayments payments,
    OnlinePaymentAlerts alerts,
    Telegram.AfterCommit afterCommit,
    ILogger<WlcmPaymentHandler> logger) : IWlcmWebhookHandler
{
    public async Task HandlePaymentAsync(WlcmPaymentEvent e, CancellationToken ct)
    {
        if (e.State is WlcmPaymentState.Pending or WlcmPaymentState.Created)
        {
            return;
        }

        var status = await wlcm.Orders.GetStatusAsync(e.OrderId, ct);
        var rowId = await db.InvoicePaymentOrders.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.WlcmOrderId == e.OrderId)
            .Select(row => (long?)row.Id)
            .SingleOrDefaultAsync(ct);
        if (rowId is null)
        {
            await UnknownOrderAsync(e, status, ct);
            return;
        }

        // Only a paid event names the payment that came in. A cancel names the attempt that was dropped (WLCM sends one for
        // every dropped attempt, also after another one paid), so for it the payment is the one the status shows.
        var eventPaymentId = e.State == WlcmPaymentState.Success ? e.PaymentId : null;
        var outcome = await payments.ApplyAsync(rowId.Value, eventPaymentId, status, CancellationToken.None);
        LogApplied(logger, e.OrderId, (int)status.State, outcome.ToString());
    }

    /// <summary>Step 19c has no subscriptions: such an event is only logged.</summary>
    public Task HandleSubscriptionAsync(WlcmSubscriptionEvent e, CancellationToken ct)
    {
        LogSubscriptionIgnored(logger, e.Event.Value);
        return Task.CompletedTask;
    }

    /// <summary>
    /// An order this database does not know. Ours (this environment's prefix) and paid: an order lost before its id was
    /// stored, so the owners hear once. Anything else belongs to another database or environment sharing the keys.
    /// </summary>
    private async Task UnknownOrderAsync(WlcmPaymentEvent e, WlcmOrderInfo status, CancellationToken ct)
    {
        var ours = status.ExternalOrderId?.StartsWith(billing.OrderPrefix + "-", StringComparison.Ordinal) == true;
        if (!ours || status.State != WlcmPaymentState.Success || status.IsCancelled)
        {
            LogUnknownOrder(logger, e.OrderId, ours);
            return;
        }

        if (await alerts.OrphanAsync(status, CancellationToken.None))
        {
            await db.SaveChangesAsync(CancellationToken.None);
            afterCommit.Run();
            LogOrphan(logger, e.OrderId);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "WLCM webhook for order {OrderId} (state {State}): {Outcome}")]
    private static partial void LogApplied(ILogger logger, long orderId, int state, string outcome);

    [LoggerMessage(Level = LogLevel.Information, Message = "WLCM webhook for an order this database does not have: {OrderId} (this environment's prefix: {Ours})")]
    private static partial void LogUnknownOrder(ILogger logger, long orderId, bool ours);

    [LoggerMessage(Level = LogLevel.Warning, Message = "WLCM paid order {OrderId} has this environment's prefix but no row: owners alerted")]
    private static partial void LogOrphan(ILogger logger, long orderId);

    [LoggerMessage(Level = LogLevel.Information, Message = "WLCM subscription event {Event} ignored (no subscriptions)")]
    private static partial void LogSubscriptionIgnored(ILogger logger, string @event);
}
