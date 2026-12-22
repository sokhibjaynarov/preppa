using System.Globalization;
using System.Net;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Owner;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain.Finance;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Wlcm;
using Wlcm.Orders;

namespace Preppa.Api.Billing.Online;

/// <summary>
/// <c>wlcm-reconcile</c>, every 10 minutes (step 19c): the webhook is not required. Every open WLCM order's status is
/// read: paid → written (<see cref="OnlinePayments"/>), cancelled at WLCM → closed here, still unpaid while its invoice
/// was closed by hand or cancelled → cancelled at WLCM (then read again: it may have been paid meanwhile), not known to
/// WLCM (404) → <c>unknown</c>, which is an answer, not a problem. A cancelled or <c>unknown</c> order is still read for
/// <see cref="RereadFor"/>, seldom (<see cref="IsRereadDue"/>), and goes the same way. A <c>creating</c> row older than
/// <see cref="StaleCreating"/> lost its process and becomes <c>unknown</c>. When WLCM refuses every call, or answers
/// 401/403 (a revoked key, a server IP not on WLCM's list), the run fails with the cause (Monitoring page) and the owners
/// hear at most every <see cref="AlertInterval"/> (<c>owner.wlcm_unavailable</c>). Nothing runs without WLCM keys.
/// </summary>
public sealed partial class WlcmReconcileJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<WlcmReconcileJob> logger)
{
    public const string Id = "wlcm-reconcile";

    public const string Cron = "*/10 * * * *";

    public const string ThrottleKey = "wlcm:unavailable";

    public static readonly TimeSpan AlertInterval = TimeSpan.FromHours(6);

    public static readonly TimeSpan StaleCreating = InvoicePaymentOrders.StaleCreating;

    /// <summary>How long an order is still read after it was cancelled or became unknown.</summary>
    public static readonly TimeSpan RereadFor = TimeSpan.FromDays(3);

    private static readonly TimeSpan RereadEvery = TimeSpan.FromHours(1);

    /// <summary>The time between two runs (<see cref="Cron"/>).</summary>
    private static readonly TimeSpan RunInterval = TimeSpan.FromMinutes(10);

    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 120)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (await RunOnceAsync(null, null, cancellationToken) is { } problem)
        {
            throw new WlcmUnavailableException(problem);
        }
    }

    /// <param name="onlyCookIds">Only these cooks' orders (tests); null: every cook.</param>
    /// <param name="onlyOwnerTelegramIds">Only these owners hear about a problem (tests); null: every owner.</param>
    /// <returns>The problem (the call and WLCM's HTTP status and error code, never a key), or null.</returns>
    public async Task<string?> RunOnceAsync(
        IReadOnlyCollection<long>? onlyCookIds, IReadOnlyCollection<long>? onlyOwnerTelegramIds, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        if (!services.GetRequiredService<OnlineBilling>().IsEnabled || services.GetService<IWlcmClient>() is null)
        {
            return null;
        }

        var db = services.GetRequiredService<PreppaDbContext>();
        var now = time.GetUtcNow();
        var cutoff = now - StaleCreating;
        await Rows(db, onlyCookIds)
            .Where(row => row.Status == InvoicePaymentOrderStatus.Creating && row.CreatedAt < cutoff)
            .ExecuteUpdateAsync(
                set => set.SetProperty(row => row.Status, InvoicePaymentOrderStatus.Unknown).SetProperty(row => row.UpdatedAt, now),
                cancellationToken);

        var rereadFrom = now - RereadFor;
        var known = await Rows(db, onlyCookIds).AsNoTracking()
            .Where(row => row.WlcmOrderId != null
                && (row.Status == InvoicePaymentOrderStatus.Open
                    || ((row.Status == InvoicePaymentOrderStatus.Cancelled || row.Status == InvoicePaymentOrderStatus.Unknown)
                        && row.UpdatedAt > rereadFrom)))
            .OrderBy(row => row.Id)
            .Select(row => new KnownOrder(row.Id, row.InvoiceId, row.WlcmOrderId!.Value, row.Status, row.UpdatedAt))
            .ToListAsync(cancellationToken);
        var orders = known.Where(order => order.Status == InvoicePaymentOrderStatus.Open || IsRereadDue(now - order.UpdatedAt)).ToList();

        var succeeded = 0;
        string? firstProblem = null;
        var refused = false;
        foreach (var order in orders)
        {
            try
            {
                await ReconcileAsync(order, cancellationToken);
                succeeded++;
            }
            catch (Exception exception) when (IsWlcmFailure(exception, cancellationToken))
            {
                var problem = Describe(exception);
                firstProblem ??= problem;
                refused |= exception is WlcmApiException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden };
                LogOrderFailed(logger, order.InvoiceId, order.WlcmOrderId, problem);
            }
        }

        if (orders.Count == 0)
        {
            // Nothing to reconcile, but one cheap read still tells a refusing WLCM from a working one: a server IP WLCM has
            // not whitelisted (or a revoked key) fails every create, so no order ever stays open.
            try
            {
                await services.GetRequiredService<IWlcmClient>().Partner.GetMeAsync(cancellationToken);
            }
            catch (Exception exception) when (IsWlcmFailure(exception, cancellationToken))
            {
                firstProblem = Describe(exception);
            }
        }

        if (firstProblem is null || (succeeded > 0 && !refused))
        {
            return null;
        }

        var alerted = await AlertAsync(firstProblem, onlyOwnerTelegramIds, cancellationToken);
        LogUnavailable(logger, firstProblem, succeeded, orders.Count, alerted);
        return firstProblem;
    }

    /// <summary>
    /// Whether this run reads an order again that was cancelled (or became unknown) <paramref name="sinceClosed"/> ago. A
    /// cancel can be only the payer's first attempt: they try again on the same page, and WLCM repeats the webhook of that
    /// payment for half an hour only. People try again at once, so every run of the first hour reads the order, then one
    /// run an hour: under eighty calls in the whole <see cref="RereadFor"/>.
    /// </summary>
    public static bool IsRereadDue(TimeSpan sinceClosed) =>
        sinceClosed < RereadFor
        && (sinceClosed < RereadEvery || sinceClosed.Ticks % RereadEvery.Ticks < RunInterval.Ticks);

    private sealed record KnownOrder(long Id, long InvoiceId, long WlcmOrderId, InvoicePaymentOrderStatus Status, DateTimeOffset UpdatedAt);

    /// <summary>A failed WLCM call: its answer, the network, or its timeout (not this run being stopped).</summary>
    private static bool IsWlcmFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is WlcmApiException or HttpRequestException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    /// <summary>One order, in a scope of its own (a fresh context per order).</summary>
    private async Task ReconcileAsync(KnownOrder order, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var wlcm = services.GetRequiredService<IWlcmClient>();
        var payments = services.GetRequiredService<OnlinePayments>();

        WlcmOrderInfo status;
        try
        {
            status = await wlcm.Orders.GetStatusAsync(order.WlcmOrderId, cancellationToken);
        }
        catch (WlcmApiException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            await payments.NotKnownToWlcmAsync(order.Id, CancellationToken.None);
            return;
        }

        if (Settled(status))
        {
            await payments.ApplyAsync(order.Id, null, status, CancellationToken.None);
            return;
        }

        var db = services.GetRequiredService<PreppaDbContext>();
        var invoiceStatus = await db.Invoices.IgnoreQueryFilters([TenantFilter.Name])
            .Where(invoice => invoice.Id == order.InvoiceId).Select(invoice => invoice.Status).SingleAsync(cancellationToken);
        if (invoiceStatus == InvoiceStatus.Pending)
        {
            return;
        }

        // Closed by hand or cancelled: nobody should pay this order any more.
        var cancelled = await wlcm.Orders.CancelAsync(order.WlcmOrderId, cancellationToken);
        var after = await wlcm.Orders.GetStatusAsync(order.WlcmOrderId, cancellationToken);
        if (Settled(after))
        {
            // Paid meanwhile (→ unapplied, the owners hear) or cancelled now (→ closed here).
            await payments.ApplyAsync(order.Id, null, after, CancellationToken.None);
        }
        else if (cancelled)
        {
            var now = time.GetUtcNow();
            await Rows(db, null)
                .Where(row => row.Id == order.Id && row.Status == InvoicePaymentOrderStatus.Open)
                .ExecuteUpdateAsync(
                    set => set.SetProperty(row => row.Status, InvoicePaymentOrderStatus.Cancelled).SetProperty(row => row.UpdatedAt, now),
                    CancellationToken.None);
        }
        else
        {
            LogCancelRefused(logger, order.InvoiceId, order.WlcmOrderId);
        }
    }

    /// <summary>Paid or cancelled at WLCM: <see cref="OnlinePayments.ApplyAsync"/> has something to write.</summary>
    private static bool Settled(WlcmOrderInfo status) =>
        status.IsCancelled
        || status.State is WlcmPaymentState.Success or WlcmPaymentState.CancelledBeforePayment or WlcmPaymentState.CancelledAfterPayment;

    private static IQueryable<InvoicePaymentOrder> Rows(PreppaDbContext db, IReadOnlyCollection<long>? onlyCookIds)
    {
        var rows = db.InvoicePaymentOrders.IgnoreQueryFilters([TenantFilter.Name]);
        return onlyCookIds is null ? rows : rows.Where(row => onlyCookIds.Contains(row.CookId));
    }

    /// <summary>The call and WLCM's answer: "WLCM: HTTP 403 ip_not_allowed", "WLCM: HttpRequestException".</summary>
    private static string Describe(Exception exception) => exception switch
    {
        WlcmApiException { StatusCode: { } code } api => string.Create(
            CultureInfo.InvariantCulture, $"WLCM {api.Method} {api.Path}: HTTP {(int)code}{(api.ErrorCode is { } error ? " " + error : "")}"),
        WlcmApiException api => $"WLCM {api.Method} {api.Path}: {(api.OutcomeUnknown ? "no answer" : "error")}",
        _ => "WLCM: " + exception.GetType().Name,
    };

    private async Task<bool> AlertAsync(string problem, IReadOnlyCollection<long>? onlyOwnerTelegramIds, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<PreppaDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await AlertThrottles.TryTakeAsync(db, ThrottleKey, time.GetUtcNow(), AlertInterval, cancellationToken))
        {
            return false;
        }

        var alerts = services.GetRequiredService<PlatformAlerts>();
        foreach (var owner in await services.GetRequiredService<OwnerBot>().OwnersAsync(cancellationToken))
        {
            if (onlyOwnerTelegramIds is null || onlyOwnerTelegramIds.Contains(owner.TelegramUserId))
            {
                await alerts.SendAsync(owner.TelegramUserId, owner.Language, "owner.wlcm_unavailable", null, null, cancellationToken, ("problem", problem));
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        services.GetRequiredService<AfterCommit>().Run();
        return true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "WLCM reconcile of invoice {InvoiceId} (order {WlcmOrderId}) failed: {Problem}")]
    private static partial void LogOrderFailed(ILogger logger, long invoiceId, long wlcmOrderId, string problem);

    [LoggerMessage(Level = LogLevel.Warning, Message = "WLCM refused to cancel order {WlcmOrderId} of closed invoice {InvoiceId}; it stays open")]
    private static partial void LogCancelRefused(ILogger logger, long invoiceId, long wlcmOrderId);

    [LoggerMessage(Level = LogLevel.Error, Message = "WLCM is unavailable: {Problem} ({Succeeded} of {Total} orders read); owners alerted now: {Alerted}")]
    private static partial void LogUnavailable(ILogger logger, string problem, int succeeded, int total, bool alerted);
}

/// <summary>Fails the Hangfire run with the problem as its message (no key, no secret).</summary>
public sealed class WlcmUnavailableException(string problem) : Exception($"WLCM unavailable: {problem}.");
