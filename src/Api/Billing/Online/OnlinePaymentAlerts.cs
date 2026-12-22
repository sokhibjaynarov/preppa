using System.Globalization;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain.Finance;
using Preppa.Domain.Users;
using Wlcm;
using Wlcm.Orders;

namespace Preppa.Api.Billing.Online;

/// <summary>Why WLCM money did not go on its invoice (the <c>owner.wlcm_reason.*</c> texts).</summary>
public enum UnappliedReason
{
    /// <summary>The owner already marked the invoice paid by hand (the text names the date and the method).</summary>
    InvoicePaid,

    /// <summary>The invoice was already paid through an app, by another WLCM order of it.</summary>
    InvoicePaidOnline,

    InvoiceCancelled,

    /// <summary>The paid amount is not the order's amount.</summary>
    AmountMismatch,

    /// <summary>The order already took another payment.</summary>
    SecondPayment,

    /// <summary>A sandbox payment of a cook the test keys are not for: not real money.</summary>
    Sandbox,
}

/// <summary>
/// The owners' alerts about WLCM money (step 19c), each once per event: money that did not go on its invoice (key
/// <c>wlcm-unapplied:&lt;paymentId&gt;</c>), so the owner can return it from the WLCM dashboard, and a refund of a paid
/// order (key <c>wlcm-refunded:&lt;orderId&gt;</c>), and a paid order of this environment the database does not have
/// (key <c>wlcm-orphan:&lt;orderId&gt;:&lt;paymentId&gt;</c>). Queued on the caller's context: the caller saves.
/// </summary>
public sealed class OnlinePaymentAlerts(PlatformAlerts alerts, BotTexts texts)
{
    public async Task UnappliedAsync(
        string cookName,
        Invoice invoice,
        InvoicePaymentMethod provider,
        UzsAmount amount,
        long orderAmount,
        long? paymentId,
        long wlcmOrderId,
        UnappliedReason reason,
        CancellationToken cancellationToken)
    {
        var key = "wlcm-unapplied:" + (paymentId?.ToString(CultureInfo.InvariantCulture) ?? "order-" + wlcmOrderId.ToString(CultureInfo.InvariantCulture));

        // NotifyOwnersOnceAsync takes the values per owner language synchronously: the reason is read for each first.
        var reasons = new Dictionary<Language, string>();
        foreach (var language in Enum.GetValues<Language>())
        {
            var method = reason == UnappliedReason.InvoicePaid ? await MethodAsync(invoice.Method, language, cancellationToken) : null;
            reasons[language] = await texts.GetAsync(
                ReasonKey(reason), language, null, cancellationToken, ReasonValues(reason, invoice, orderAmount, method, language));
        }

        await alerts.NotifyOwnersOnceAsync(
            key,
            "owner.wlcm_payment_unapplied",
            language =>
            [
                ("cook", cookName), ("provider", OnlineProviders.Label(provider)), ("amount", Money(amount, language)),
                ("period", BillingMessages.Period(invoice)), ("reason", reasons[language]),
            ],
            cancellationToken);
    }

    public Task RefundedAsync(
        string cookName, Invoice invoice, InvoicePaymentMethod provider, UzsAmount amount, long wlcmOrderId, CancellationToken cancellationToken) =>
        alerts.NotifyOwnersOnceAsync(
            "wlcm-refunded:" + wlcmOrderId.ToString(CultureInfo.InvariantCulture),
            "owner.wlcm_refunded",
            language =>
            [
                ("cook", cookName), ("period", BillingMessages.Period(invoice)), ("provider", OnlineProviders.Label(provider)),
                ("amount", Money(amount, language)),
            ],
            cancellationToken);

    /// <summary>A paid order with this environment's prefix but no row here; false when already reported.</summary>
    public Task<bool> OrphanAsync(WlcmOrderInfo status, CancellationToken cancellationToken) =>
        alerts.NotifyOwnersOnceAsync(
            string.Create(CultureInfo.InvariantCulture, $"wlcm-orphan:{status.OrderId}:{status.PaymentId?.ToString(CultureInfo.InvariantCulture) ?? "none"}"),
            "owner.wlcm_orphan",
            language =>
            [
                ("amount", Money(status.Amount, language)),
                ("order", string.Create(CultureInfo.InvariantCulture, $"{status.ExternalOrderId}, WLCM #{status.OrderId}")),
            ],
            cancellationToken);

    /// <summary>Whole so'm as the bot writes money; a fraction of a so'm (never seen) is dropped.</summary>
    private static string Money(UzsAmount amount, Language language) => BillingMessages.Money(amount.Tiyin / 100, language);

    private static string ReasonKey(UnappliedReason reason) => reason switch
    {
        UnappliedReason.InvoicePaid => "owner.wlcm_reason.invoice_paid",
        UnappliedReason.InvoicePaidOnline => "owner.wlcm_reason.invoice_paid_online",
        UnappliedReason.InvoiceCancelled => "owner.wlcm_reason.invoice_cancelled",
        UnappliedReason.AmountMismatch => "owner.wlcm_reason.amount_mismatch",
        UnappliedReason.SecondPayment => "owner.wlcm_reason.second_payment",
        UnappliedReason.Sandbox => "owner.wlcm_reason.sandbox",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    /// <summary>How the owner marked the invoice paid: cash and card in the owner's language, an app by its name.</summary>
    private async Task<string> MethodAsync(InvoicePaymentMethod? method, Language language, CancellationToken cancellationToken) => method switch
    {
        InvoicePaymentMethod.Cash => await texts.GetAsync("owner.wlcm_method.cash", language, null, cancellationToken),
        InvoicePaymentMethod.Card => await texts.GetAsync("owner.wlcm_method.card", language, null, cancellationToken),
        { } app => OnlineProviders.Label(app),
        null => "—",
    };

    private static (string Name, string Value)[] ReasonValues(
        UnappliedReason reason, Invoice invoice, long orderAmount, string? method, Language language) => reason switch
    {
        UnappliedReason.InvoicePaid => [("date", PaidDate(invoice)), ("method", method ?? "—")],
        UnappliedReason.InvoicePaidOnline => [("date", PaidDate(invoice)), ("method", invoice.Method is { } paidWith ? OnlineProviders.Label(paidWith) : "—")],
        UnappliedReason.AmountMismatch => [("expected", BillingMessages.Money(orderAmount, language))],
        _ => [],
    };

    private static string PaidDate(Invoice invoice) => invoice.PaidAt is { } paidAt ? BillingMessages.Due(paidAt) : "—";
}
